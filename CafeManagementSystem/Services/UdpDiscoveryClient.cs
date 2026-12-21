using CafeShared.DTOs;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CafeManagementSystem.Services
{
    public sealed class DiscoveredCafeServer
    {
        public string ServerId { get; set; } = string.Empty;
        public string ServiceName { get; set; } = "The UIT Coffee Server";
        public string MachineName { get; set; } = string.Empty;
        public string Environment { get; set; } = string.Empty;
        public string IpAddress { get; set; } = string.Empty;
        public int HttpPort { get; set; } = 5000;
        public string BaseUrl { get; set; } = string.Empty;
        public string HealthStatus { get; set; } = "Healthy";
        public string DatabaseStatus { get; set; } = "Connected";
        public double RttMs { get; set; }
        public string DiscoveredVia { get; set; } = "UDP LAN";
    }

    /// <summary>
    /// Trình quét máy chủ CafeServer trong mạng nội bộ bằng gói tin UDP Broadcast (cổng 5001)
    /// kèm đo độ trễ vòng lặp RTT (ms) bằng Stopwatch độ phân giải cao.
    /// </summary>
    public static class UdpDiscoveryClient
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public static async Task<List<DiscoveredCafeServer>> DiscoverServersAsync(
            int udpPort = UdpDiscoveryConstants.DefaultPort,
            int timeoutMs = 1800,
            CancellationToken cancellationToken = default)
        {
            var discovered = new Dictionary<string, DiscoveredCafeServer>(StringComparer.OrdinalIgnoreCase);
            var sentTimestamps = new Dictionary<string, long>(StringComparer.Ordinal);
            var (targetEndpoints, localIps) = CollectBroadcastEndpointsAndLocalIps(udpPort);

            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
            udp.EnableBroadcast = true;

            // Tắt SIO_UDP_CONNRESET trên Windows để tránh SocketException 10054 khi 127.0.0.1 chưa mở cổng UDP
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    const int SIO_UDP_CONNRESET = -1744830452;
                    udp.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0 }, null);
                }
                catch { }
            }

            async Task SendProbeWaveAsync()
            {
                string requestId = Guid.NewGuid().ToString("N")[..12];
                var req = new UdpDiscoveryRequest
                {
                    Magic = UdpDiscoveryConstants.RequestMagic,
                    RequestId = requestId,
                    ClientSentUtcTicks = DateTime.UtcNow.Ticks
                };
                byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req));
                sentTimestamps[requestId] = Stopwatch.GetTimestamp();

                foreach (var ep in targetEndpoints)
                {
                    try
                    {
                        await udp.SendAsync(payload, payload.Length, ep);
                    }
                    catch { }
                }
            }

            await SendProbeWaveAsync();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 600, 8000));

            // Gửi đợt gói tin UDP thứ 2 sau 450ms để chống rớt gói tin trên Wi-Fi / LAN bận
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(450, timeoutCts.Token);
                    await SendProbeWaveAsync();
                }
                catch { }
            }, CancellationToken.None);

            while (!timeoutCts.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try
                {
                    result = await udp.ReceiveAsync(timeoutCts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                long recvTicks = Stopwatch.GetTimestamp();

                UdpDiscoveryResponse? resp;
                try
                {
                    string json = Encoding.UTF8.GetString(result.Buffer);
                    resp = JsonSerializer.Deserialize<UdpDiscoveryResponse>(json, JsonOpts);
                }
                catch
                {
                    continue;
                }

                if (resp == null || !string.Equals(resp.Magic, UdpDiscoveryConstants.ResponseMagic, StringComparison.Ordinal))
                    continue;

                double rttMs = 0.5;
                if (!string.IsNullOrWhiteSpace(resp.RequestId) && sentTimestamps.TryGetValue(resp.RequestId, out long sentTicks))
                {
                    double elapsedMs = (recvTicks - sentTicks) * 1000.0 / Stopwatch.Frequency;
                    rttMs = Math.Max(0.1, Math.Round(elapsedMs, 1));
                }

                IPAddress remoteIp = result.RemoteEndPoint.Address;
                bool remoteIsLoopback = IPAddress.IsLoopback(remoteIp);
                bool remoteIsSelfLocal = remoteIsLoopback || localIps.Contains(remoteIp.ToString());

                // Nếu nhận từ máy khác trong LAN: dùng chính IP nguồn gói tin;
                // Nếu Server chạy cùng máy (loopback hoặc card mạng ảo cục bộ): ưu tiên IP vật lý LAN server công bố
                string resolvedIp;
                if (!remoteIsSelfLocal)
                {
                    resolvedIp = remoteIp.ToString();
                }
                else if (!string.IsNullOrWhiteSpace(resp.IpAddress) && !resp.IpAddress.Equals("0.0.0.0", StringComparison.Ordinal))
                {
                    resolvedIp = resp.IpAddress.Trim();
                }
                else
                {
                    resolvedIp = "127.0.0.1";
                }

                int httpPort = resp.HttpPort > 0 ? resp.HttpPort : 5000;
                string baseUrl = $"http://{resolvedIp}:{httpPort}";
                string serverKey = !string.IsNullOrWhiteSpace(resp.ServerId)
                    ? resp.ServerId
                    : $"{resolvedIp}:{httpPort}";

                var candidate = new DiscoveredCafeServer
                {
                    ServerId = serverKey,
                    ServiceName = string.IsNullOrWhiteSpace(resp.ServiceName) ? "The UIT Coffee Server" : resp.ServiceName.Trim(),
                    MachineName = resp.MachineName ?? string.Empty,
                    Environment = resp.Environment ?? string.Empty,
                    IpAddress = resolvedIp,
                    HttpPort = httpPort,
                    BaseUrl = baseUrl,
                    HealthStatus = string.IsNullOrWhiteSpace(resp.HealthStatus) ? "Healthy" : resp.HealthStatus,
                    DatabaseStatus = string.IsNullOrWhiteSpace(resp.DatabaseStatus) ? "Connected" : resp.DatabaseStatus,
                    RttMs = rttMs,
                    DiscoveredVia = remoteIsLoopback ? "Localhost UDP" : "LAN Broadcast"
                };

                if (discovered.TryGetValue(serverKey, out var existing))
                {
                    // Ưu tiên bản ghi qua LAN thật (không loopback) và RTT nhỏ hơn
                    bool existingIsLoopback = existing.IpAddress == "127.0.0.1";
                    bool candidateIsLoopback = candidate.IpAddress == "127.0.0.1";

                    if ((existingIsLoopback && !candidateIsLoopback) ||
                        (existingIsLoopback == candidateIsLoopback && candidate.RttMs < existing.RttMs))
                    {
                        discovered[serverKey] = candidate;
                    }
                }
                else
                {
                    discovered[serverKey] = candidate;
                }
            }

            return discovered.Values
                .OrderByDescending(s => string.Equals(s.HealthStatus, "Healthy", StringComparison.OrdinalIgnoreCase))
                .ThenBy(s => s.RttMs)
                .ThenBy(s => s.IpAddress, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static (List<IPEndPoint> Targets, HashSet<string> LocalIps) CollectBroadcastEndpointsAndLocalIps(int udpPort)
        {
            var targets = new List<IPEndPoint>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var localIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddTarget(IPAddress addr)
            {
                string key = addr.ToString();
                if (seen.Add(key))
                    targets.Add(new IPEndPoint(addr, udpPort));
            }

            // 1. Subnet-directed broadcast cho từng card mạng IPv4 đang hoạt động (ưu tiên card vật lý trước)
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null)
                            continue;

                        localIps.Add(unicast.Address.ToString());

                        byte[] ipBytes = unicast.Address.GetAddressBytes();
                        byte[] maskBytes = unicast.IPv4Mask.GetAddressBytes();
                        if (ipBytes.Length != 4 || maskBytes.Length != 4) continue;
                        if (ipBytes[0] == 169 && ipBytes[1] == 254) continue;

                        byte[] bcastBytes = new byte[4];
                        for (int i = 0; i < 4; i++)
                            bcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);

                        AddTarget(new IPAddress(bcastBytes));
                    }
                }
            }
            catch { }

            // 2. Global LAN Broadcast 255.255.255.255
            AddTarget(IPAddress.Broadcast);

            // 3. Fallback Loopback 127.0.0.1 khi demo Client & Server cùng 1 máy
            AddTarget(IPAddress.Loopback);

            return (targets, localIps);
        }
    }
}
