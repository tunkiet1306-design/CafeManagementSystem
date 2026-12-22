using CafeServer.Data;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CafeServer.Services
{
    public sealed class UdpDiscoveryRuntimeInfo
    {
        public int FallbackHttpPort { get; set; } = 5000;
    }

    /// <summary>
    /// Dịch vụ nền lắng nghe gói tin UDP Broadcast (mặc định cổng 5001) để WinForms Client
    /// tự động tìm thấy CafeServer trong mạng LAN nội bộ mà không cần nhập tay địa chỉ IP.
    /// Tự động vô hiệu hóa khi chạy trên Cloud Linux (Render / Railway / Kubernetes).
    /// </summary>
    public sealed class UdpDiscoveryHostedService : BackgroundService
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly IConfiguration _config;
        private readonly IHostEnvironment _env;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IServer _server;
        private readonly UdpDiscoveryRuntimeInfo _runtimeInfo;
        private readonly ILogger<UdpDiscoveryHostedService> _logger;

        private readonly SemaphoreSlim _healthLock = new(1, 1);
        private DateTime _lastHealthCheckUtc = DateTime.MinValue;
        private bool _cachedDbHealthy = true;

        public UdpDiscoveryHostedService(
            IConfiguration config,
            IHostEnvironment env,
            IServiceScopeFactory scopeFactory,
            IServer server,
            UdpDiscoveryRuntimeInfo runtimeInfo,
            ILogger<UdpDiscoveryHostedService> logger)
        {
            _config = config;
            _env = env;
            _scopeFactory = scopeFactory;
            _server = server;
            _runtimeInfo = runtimeInfo;
            _logger = logger;
        }

        private bool ShouldRunDiscovery(out string skipReason)
        {
            bool enabled = _config.GetValue<bool>("UdpDiscoverySettings:Enabled", true);
            if (!enabled)
            {
                skipReason = "đã tắt qua cấu hình UdpDiscoverySettings:Enabled=false";
                return false;
            }

            bool disableOnCloudLinux = _config.GetValue<bool>("UdpDiscoverySettings:DisableOnCloudLinux", true);
            if (disableOnCloudLinux && OperatingSystem.IsLinux())
            {
                bool isCloudEnv =
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RENDER")) ||
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RENDER_EXTERNAL_HOSTNAME")) ||
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RAILWAY_ENVIRONMENT")) ||
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FLY_APP_NAME")) ||
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KUBERNETES_SERVICE_HOST")) ||
                    !_env.IsDevelopment();

                if (isCloudEnv)
                {
                    skipReason = "tự động tắt trên môi trường Cloud/Linux Production (không dùng LAN UDP Broadcast)";
                    return false;
                }
            }

            skipReason = string.Empty;
            return true;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!ShouldRunDiscovery(out string skipReason))
            {
                _logger.LogInformation("[UDP DISCOVERY] Bỏ qua dịch vụ UDP LAN Auto-Discovery ({Reason}).", skipReason);
                return;
            }

            int udpPort = _config.GetValue<int>("UdpDiscoverySettings:Port", UdpDiscoveryConstants.DefaultPort);
            if (udpPort < 1024 || udpPort > 65535)
                udpPort = UdpDiscoveryConstants.DefaultPort;

            string serviceName = _config.GetValue<string>("UdpDiscoverySettings:ServiceName") ?? "The UIT Coffee Server";

            UdpClient? udp = null;
            try
            {
                udp = new UdpClient();
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, udpPort));
                udp.EnableBroadcast = true;
            }
            catch (Exception ex)
            {
                udp?.Dispose();
                _logger.LogWarning(ex, "[UDP DISCOVERY] Không thể mở cổng UDP {Port}. Dịch vụ LAN Auto-Discovery tạm tắt.", udpPort);
                return;
            }

            using (udp)
            {
                var (primaryIp, allIps) = ResolveLanIpv4Addresses(null);
                int httpPort = ResolveActiveHttpPort();
                Console.WriteLine($"  UDP DISCOVERY : Port {udpPort} (LAN IP: {primaryIp}:{httpPort})");
                _logger.LogInformation("[UDP DISCOVERY] Đang lắng nghe UDP Broadcast trên cổng {UdpPort} (HTTP {Ip}:{HttpPort}).", udpPort, primaryIp, httpPort);

                while (!stoppingToken.IsCancellationRequested)
                {
                    UdpReceiveResult received;
                    try
                    {
                        received = await udp.ReceiveAsync(stoppingToken);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (SocketException sockEx)
                    {
                        _logger.LogDebug(sockEx, "[UDP DISCOVERY] Lỗi socket tạm thời khi nhận gói tin UDP.");
                        continue;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }

                    if (received.Buffer.Length == 0 || received.Buffer.Length > 2048)
                        continue;

                    UdpDiscoveryRequest? request;
                    try
                    {
                        string payload = Encoding.UTF8.GetString(received.Buffer);
                        request = JsonSerializer.Deserialize<UdpDiscoveryRequest>(payload, JsonOpts);
                    }
                    catch
                    {
                        continue;
                    }

                    if (request == null || !string.Equals(request.Magic, UdpDiscoveryConstants.RequestMagic, StringComparison.Ordinal))
                        continue;

                    try
                    {
                        bool dbHealthy = await CheckDbHealthCachedAsync(stoppingToken);
                        int activeHttpPort = ResolveActiveHttpPort();
                        var (bestIp, candidateIps) = ResolveLanIpv4Addresses(received.RemoteEndPoint.Address);

                        var response = new UdpDiscoveryResponse
                        {
                            Magic = UdpDiscoveryConstants.ResponseMagic,
                            RequestId = request.RequestId ?? string.Empty,
                            ServerId = $"{Environment.MachineName}:{activeHttpPort}",
                            ServiceName = serviceName,
                            MachineName = Environment.MachineName,
                            Environment = _env.EnvironmentName,
                            IpAddress = bestIp,
                            CandidateIps = candidateIps,
                            HttpPort = activeHttpPort,
                            BaseUrl = $"http://{bestIp}:{activeHttpPort}",
                            SignalRPath = SignalREvents.HubUrl,
                            HealthStatus = dbHealthy ? "Healthy" : "Degraded",
                            DatabaseStatus = dbHealthy ? "Connected" : "Disconnected",
                            ServerTimeUtc = DateTime.UtcNow
                        };

                        byte[] respBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response));
                        await udp.SendAsync(respBytes, respBytes.Length, received.RemoteEndPoint);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[UDP DISCOVERY] Không thể phản hồi UDP tới {RemoteEndPoint}", received.RemoteEndPoint);
                    }
                }
            }
        }

        private async Task<bool> CheckDbHealthCachedAsync(CancellationToken ct)
        {
            if ((DateTime.UtcNow - _lastHealthCheckUtc).TotalSeconds < 5)
                return _cachedDbHealthy;

            await _healthLock.WaitAsync(ct);
            try
            {
                if ((DateTime.UtcNow - _lastHealthCheckUtc).TotalSeconds < 5)
                    return _cachedDbHealthy;

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
                using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                checkCts.CancelAfter(TimeSpan.FromSeconds(2));
                _cachedDbHealthy = await db.Database.CanConnectAsync(checkCts.Token);
                _lastHealthCheckUtc = DateTime.UtcNow;
                return _cachedDbHealthy;
            }
            catch
            {
                _cachedDbHealthy = false;
                _lastHealthCheckUtc = DateTime.UtcNow;
                return false;
            }
            finally
            {
                _healthLock.Release();
            }
        }

        private int ResolveActiveHttpPort()
        {
            try
            {
                var feature = _server.Features.Get<IServerAddressesFeature>();
                if (feature?.Addresses != null)
                {
                    foreach (string addr in feature.Addresses)
                    {
                        // Xử lý cả dạng http://+:5000, http://*:5000 hoặc http://[::]:5000
                        string normalized = addr.Replace("://+:", "://localhost:").Replace("://*:", "://localhost:");
                        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Port > 0)
                        {
                            if (string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
                                return uri.Port;
                        }
                    }

                    foreach (string addr in feature.Addresses)
                    {
                        string normalized = addr.Replace("://+:", "://localhost:").Replace("://*:", "://localhost:");
                        if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Port > 0)
                            return uri.Port;
                    }
                }
            }
            catch { }

            return _runtimeInfo.FallbackHttpPort > 0 ? _runtimeInfo.FallbackHttpPort : 5000;
        }

        private static (string BestIp, List<string> AllLanIps) ResolveLanIpv4Addresses(IPAddress? requesterIp)
        {
            var candidates = new List<(IPAddress Ip, IPAddress? Mask, int Priority, bool IsVirtual)>();

            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up)
                        continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    string desc = $"{nic.Name} {nic.Description}".ToLowerInvariant();
                    bool isVirtual = desc.Contains("virtual") || desc.Contains("vmware") ||
                                     desc.Contains("vbox") || desc.Contains("hyper-v") ||
                                     desc.Contains("wsl") || desc.Contains("docker") ||
                                     desc.Contains("vethernet") || desc.Contains("loopback") ||
                                     desc.Contains("tap") || desc.Contains("tailscale") ||
                                     desc.Contains("zerotier") || desc.Contains("openvpn");

                    var ipProps = nic.GetIPProperties();
                    bool hasGateway = ipProps.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address));

                    foreach (var unicast in ipProps.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                            continue;
                        if (IPAddress.IsLoopback(unicast.Address))
                            continue;

                        byte[] bytes = unicast.Address.GetAddressBytes();
                        // Bỏ qua địa chỉ link-local APIPA 169.254.x.x
                        if (bytes[0] == 169 && bytes[1] == 254)
                            continue;

                        int priority = 0;
                        if (!isVirtual) priority += 100;
                        if (hasGateway) priority += 50;
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                            nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                            priority += 30;
                        if (IsPrivateIpv4(bytes)) priority += 20;

                        candidates.Add((unicast.Address, unicast.IPv4Mask, priority, isVirtual));
                    }
                }
            }
            catch { }

            var ordered = candidates
                .OrderByDescending(c => c.Priority)
                .ToList();

            var distinctIps = ordered
                .Select(c => c.Ip.ToString())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Nếu gói tin đến từ chính máy chủ (cùng máy) thì luôn ưu tiên trả về IP card mạng vật lý LAN (Wi-Fi/Ethernet) cao nhất
            bool fromSelfHost = requesterIp != null &&
                                (IPAddress.IsLoopback(requesterIp) || ordered.Any(c => c.Ip.Equals(requesterIp)));

            // Nếu gói tin đến từ máy khác trên một subnet LAN cụ thể, ưu tiên trả về đúng IP cùng subnet đó
            if (!fromSelfHost &&
                requesterIp != null &&
                requesterIp.AddressFamily == AddressFamily.InterNetwork)
            {
                foreach (var c in ordered)
                {
                    if (c.Mask != null && IsInSameSubnet(c.Ip, requesterIp, c.Mask))
                        return (c.Ip.ToString(), distinctIps);
                }
            }

            if (distinctIps.Count > 0)
                return (distinctIps[0], distinctIps);

            return ("127.0.0.1", new List<string> { "127.0.0.1" });
        }

        private static bool IsPrivateIpv4(byte[] b)
        {
            if (b.Length != 4) return false;
            return b[0] == 10
                   || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                   || (b[0] == 192 && b[1] == 168);
        }

        private static bool IsInSameSubnet(IPAddress a, IPAddress b, IPAddress mask)
        {
            byte[] ab = a.GetAddressBytes();
            byte[] bb = b.GetAddressBytes();
            byte[] mb = mask.GetAddressBytes();
            if (ab.Length != 4 || bb.Length != 4 || mb.Length != 4) return false;

            for (int i = 0; i < 4; i++)
            {
                if ((ab[i] & mb[i]) != (bb[i] & mb[i]))
                    return false;
            }
            return true;
        }
    }
}
