using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;

namespace CafeManagementSystem.Services
{
    public static class SignalRService
    {
        public static HubConnection? Connection { get; private set; }

        public static event Action<string>? OnPongReceived;
        public static event Action<TableStatusChangedEvent>? OnTableStatusChanged;
        public static event Action<OrderStatusChangedEvent>? OnOrderStatusChanged;
        public static event Action<OrderDto>? OnNewOrderReceived;
        public static event Action<OrderDto>? OnOrderPushedToKds;
        public static event Action<SupportRequestDto>? OnSupportRequestReceived;
        public static event Action? OnMenuRefreshed;
        public static event Action<JsonElement>? OnLowStockWarning;
        public static event Action<PaymentSuccessEvent>? OnPaymentSuccess;
        public static event Action<ItemOutOfStockEvent>? OnItemOutOfStock;

        public static async Task<(bool Success, string Message)> ConnectAsync(string roleGroup)
        {
            try
            {
                await DisconnectAsync();

                string hubUrl = $"{AppSession.ServerUrl.TrimEnd('/')}{SignalREvents.HubUrl}";
                Connection = new HubConnectionBuilder()
                    .WithUrl(hubUrl)
                    .WithAutomaticReconnect()
                    .Build();

                Connection.On<string>("Pong", msg => OnPongReceived?.Invoke(msg));
                Connection.On<TableStatusChangedEvent>(SignalREvents.UpdateTableStatus, evt => OnTableStatusChanged?.Invoke(evt));
                Connection.On<OrderStatusChangedEvent>(SignalREvents.UpdateOrderStatus, evt => OnOrderStatusChanged?.Invoke(evt));
                Connection.On<OrderDto>(SignalREvents.ReceiveNewOrder, order => OnNewOrderReceived?.Invoke(order));
                Connection.On<OrderDto>(SignalREvents.PushToKDS, order => OnOrderPushedToKds?.Invoke(order));
                Connection.On<SupportRequestDto>(SignalREvents.NotifySupportRequest, req => OnSupportRequestReceived?.Invoke(req));
                Connection.On(SignalREvents.RefreshMenu, () => OnMenuRefreshed?.Invoke());
                Connection.On<JsonElement>(SignalREvents.LowStockWarning, evt => OnLowStockWarning?.Invoke(evt));
                Connection.On<PaymentSuccessEvent>(SignalREvents.NotifyPaymentSuccess, evt => OnPaymentSuccess?.Invoke(evt));
                Connection.On<ItemOutOfStockEvent>(SignalREvents.NotifyItemOutOfStock, evt => OnItemOutOfStock?.Invoke(evt));

                await Connection.StartAsync();
                await Connection.InvokeAsync("JoinRoleGroup", roleGroup);

                return (true, $"Đã kết nối SignalR ({Connection.ConnectionId}) - Nhóm: {roleGroup}");
            }
            catch (Exception ex)
            {
                return (false, $"Lỗi kết nối SignalR: {ex.Message}");
            }
        }

        public static async Task JoinTableGroupAsync(int maBan)
        {
            if (Connection?.State == HubConnectionState.Connected)
                await Connection.InvokeAsync("JoinTableGroup", maBan);
        }

        public static async Task LeaveTableGroupAsync(int maBan)
        {
            if (Connection?.State == HubConnectionState.Connected)
                await Connection.InvokeAsync("LeaveTableGroup", maBan);
        }

        public static async Task SendPingAsync(string clientName)
        {
            if (Connection?.State == HubConnectionState.Connected)
                await Connection.InvokeAsync("Ping", clientName);
        }

        public static async Task DisconnectAsync()
        {
            if (Connection != null)
            {
                await Connection.DisposeAsync();
                Connection = null;
            }
        }
    }
}