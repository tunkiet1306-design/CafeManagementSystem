using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.SignalR.Client;

namespace CafeManagementSystem.Services
{
    public static class SignalRService
    {
        public static HubConnection? Connection { get; private set; }
        public static bool IsConnected => Connection?.State == HubConnectionState.Connected;

        private static string? _currentRoleGroup;
        private static int? _currentTableId;
        private static readonly HashSet<string> _additionalGroups = new();

        public static event Action<string>? OnPongReceived;
        public static event Action<TableStatusChangedEvent>? OnTableStatusChanged;
        public static event Action<OrderStatusChangedEvent>? OnOrderStatusChanged;
        public static event Action<OrderDto>? OnNewOrderReceived;
        public static event Action<OrderDto>? OnOrderPushedToKds;
        public static event Action<SupportRequestDto>? OnSupportRequestReceived;
        public static event Action<SupportResolvedEvent>? OnSupportRequestResolved;
        public static event Action? OnMenuRefreshed;
        public static event Action<LowStockAlertDto>? OnLowStockWarning;
        public static event Action<PaymentSuccessEvent>? OnPaymentSuccess;
        public static event Action<ItemOutOfStockEvent>? OnItemOutOfStock;
        public static event Action<TableSessionEndedEvent>? OnTableSessionEnded;
        public static event Action<TableTransferredEvent>? OnTableTransferred;
        public static event Action<StaffStatusChangedEvent>? OnStaffStatusChanged;
        public static event Action<SessionRevokedEvent>? OnSessionRevoked;
        public static event Action<bool, string>? OnConnectionStateChanged;

        public static async Task<(bool Success, string Message)> ConnectAsync(string roleGroup)
        {
            try
            {
                await DisconnectAsync();

                _currentRoleGroup = roleGroup;
                _currentTableId = null;

                string hubUrl = $"{AppSession.ServerUrl.TrimEnd('/')}{SignalREvents.HubUrl}";
                Connection = new HubConnectionBuilder()
                    .WithUrl(hubUrl, options =>
                    {
                        options.AccessTokenProvider = () => Task.FromResult(AppSession.AccessToken);
                    })
                    .WithAutomaticReconnect(new[]
                    {
                        TimeSpan.Zero,
                        TimeSpan.FromSeconds(2),
                        TimeSpan.FromSeconds(5),
                        TimeSpan.FromSeconds(10),
                        TimeSpan.FromSeconds(15),
                        TimeSpan.FromSeconds(30)
                    })
                    .Build();

                Connection.ServerTimeout = TimeSpan.FromSeconds(60);
                Connection.KeepAliveInterval = TimeSpan.FromSeconds(15);

                Connection.Reconnecting += ex =>
                {
                    OnConnectionStateChanged?.Invoke(false, "Đang kết nối lại...");
                    return Task.CompletedTask;
                };

                Connection.Reconnected += async _ =>
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(_currentRoleGroup))
                            await Connection.InvokeAsync("JoinRoleGroup", _currentRoleGroup);

                        List<string> extraGroups;
                        lock (_additionalGroups)
                            extraGroups = _additionalGroups.ToList();
                        foreach (string grp in extraGroups)
                        {
                            if (!string.Equals(grp, _currentRoleGroup, StringComparison.Ordinal))
                                await Connection.InvokeAsync("JoinRoleGroup", grp);
                        }

                        if (_currentTableId.HasValue)
                            await Connection.InvokeAsync("JoinTableGroup", _currentTableId.Value);

                        OnConnectionStateChanged?.Invoke(true, "Đang trực tuyến");
                    }
                    catch
                    {
                        OnConnectionStateChanged?.Invoke(false, "Lỗi đồng bộ kết nối");
                    }
                };

                Connection.Closed += ex =>
                {
                    OnConnectionStateChanged?.Invoke(false, "Mất kết nối");
                    return Task.CompletedTask;
                };

                Connection.On<string>("Pong", msg => OnPongReceived?.Invoke(msg));
                Connection.On<TableStatusChangedEvent>(SignalREvents.UpdateTableStatus, evt => OnTableStatusChanged?.Invoke(evt));
                Connection.On<OrderStatusChangedEvent>(SignalREvents.UpdateOrderStatus, evt => OnOrderStatusChanged?.Invoke(evt));
                Connection.On<OrderDto>(SignalREvents.ReceiveNewOrder, order => OnNewOrderReceived?.Invoke(order));
                Connection.On<OrderDto>(SignalREvents.PushToKDS, order => OnOrderPushedToKds?.Invoke(order));
                Connection.On<SupportRequestDto>(SignalREvents.NotifySupportRequest, req => OnSupportRequestReceived?.Invoke(req));
                Connection.On<SupportResolvedEvent>(SignalREvents.SupportRequestResolved, evt => OnSupportRequestResolved?.Invoke(evt));
                Connection.On(SignalREvents.RefreshMenu, () => OnMenuRefreshed?.Invoke());
                Connection.On<LowStockAlertDto>(SignalREvents.LowStockWarning, evt => OnLowStockWarning?.Invoke(evt));
                Connection.On<PaymentSuccessEvent>(SignalREvents.NotifyPaymentSuccess, evt => OnPaymentSuccess?.Invoke(evt));
                Connection.On<ItemOutOfStockEvent>(SignalREvents.NotifyItemOutOfStock, evt => OnItemOutOfStock?.Invoke(evt));
                Connection.On<TableSessionEndedEvent>(SignalREvents.NotifyTableSessionEnded, evt => OnTableSessionEnded?.Invoke(evt));
                Connection.On<TableTransferredEvent>(SignalREvents.NotifyTableTransferred, evt => OnTableTransferred?.Invoke(evt));
                Connection.On<StaffStatusChangedEvent>(SignalREvents.StaffStatusChanged, evt => OnStaffStatusChanged?.Invoke(evt));
                Connection.On<SessionRevokedEvent>(SignalREvents.ForceLogout, evt => OnSessionRevoked?.Invoke(evt));

                using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                await Connection.StartAsync(connectCts.Token);
                await Connection.InvokeAsync("JoinRoleGroup", roleGroup, connectCts.Token);

                OnConnectionStateChanged?.Invoke(true, "Đang trực tuyến");
                return (true, "Đã kết nối trực tuyến với máy chủ.");
            }
            catch (OperationCanceledException)
            {
                OnConnectionStateChanged?.Invoke(false, "Quá thời gian kết nối");
                return (false, "Kết nối SignalR bị quá thời gian (8 giây). Hệ thống vẫn hoạt động ở chế độ ngoại tuyến.");
            }
            catch (Exception ex)
            {
                OnConnectionStateChanged?.Invoke(false, "Ngoại tuyến");
                return (false, $"Không thể kết nối đồng bộ thời gian thực: {ex.Message}");
            }
        }

        public static async Task JoinAdditionalGroupAsync(string roleGroup)
        {
            if (string.IsNullOrWhiteSpace(roleGroup)) return;

            lock (_additionalGroups)
                _additionalGroups.Add(roleGroup);

            if (Connection?.State == HubConnectionState.Connected)
            {
                try { await Connection.InvokeAsync("JoinRoleGroup", roleGroup); }
                catch { }
            }
        }

        public static async Task LeaveAdditionalGroupAsync(string roleGroup)
        {
            if (string.IsNullOrWhiteSpace(roleGroup)) return;

            lock (_additionalGroups)
                _additionalGroups.Remove(roleGroup);

            if (string.Equals(roleGroup, _currentRoleGroup, StringComparison.Ordinal))
                return;

            var conn = Connection;
            if (conn?.State == HubConnectionState.Connected)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await conn.InvokeAsync("LeaveRoleGroup", roleGroup, cts.Token);
                }
                catch { }
            }
        }

        public static async Task JoinTableGroupAsync(int maBan)
        {
            _currentTableId = maBan;
            if (Connection?.State == HubConnectionState.Connected)
                await Connection.InvokeAsync("JoinTableGroup", maBan);
        }

        public static async Task LeaveTableGroupAsync(int maBan)
        {
            if (_currentTableId == maBan)
                _currentTableId = null;

            var conn = Connection;
            if (conn?.State == HubConnectionState.Connected)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await conn.InvokeAsync("LeaveTableGroup", maBan, cts.Token);
                }
                catch { }
            }
        }

        public static async Task SendPingAsync(string clientName)
        {
            if (Connection?.State == HubConnectionState.Connected)
                await Connection.InvokeAsync("Ping", clientName);
        }

        public static async Task DisconnectAsync()
        {
            _currentRoleGroup = null;
            _currentTableId = null;
            lock (_additionalGroups)
                _additionalGroups.Clear();
            var conn = Connection;
            Connection = null;

            if (conn != null)
            {
                try
                {
                    var disposeTask = conn.DisposeAsync().AsTask();
                    await Task.WhenAny(disposeTask, Task.Delay(TimeSpan.FromSeconds(2.5)));
                }
                catch { }
            }
        }
    }
}
