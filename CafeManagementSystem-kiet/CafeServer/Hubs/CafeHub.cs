using CafeServer.Data;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace CafeServer.Hubs
{
    public class CafeHub : Hub
    {
        // Lưu ánh xạ ConnectionId -> MaBan để phát hiện Client 1 tắt ngang hoặc rớt mạng
        private static readonly ConcurrentDictionary<string, int> _connectionTables = new();
        private readonly IServiceScopeFactory _scopeFactory;

        public CafeHub(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public async Task JoinRoleGroup(string groupName)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
            Console.WriteLine($"[SignalR] Connection {Context.ConnectionId} đã vào nhóm {groupName}");
        }

        public async Task JoinTableGroup(int maBan)
        {
            _connectionTables[Context.ConnectionId] = maBan;
            await Groups.AddToGroupAsync(Context.ConnectionId, SignalREvents.TableGroup(maBan));
            Console.WriteLine($"[SignalR] Connection {Context.ConnectionId} đã vào nhóm {SignalREvents.TableGroup(maBan)}");
        }

        public async Task LeaveTableGroup(int maBan)
        {
            _connectionTables.TryRemove(Context.ConnectionId, out _);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, SignalREvents.TableGroup(maBan));
        }

        public async Task Ping(string clientName)
        {
            await Clients.Caller.SendAsync("Pong", $"Server nhận kết nối từ {clientName} lúc {DateTime.Now:HH:mm:ss}");
        }

        public override Task OnConnectedAsync()
        {
            Console.WriteLine($"[SignalR] Client kết nối: {Context.ConnectionId}");
            return base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            Console.WriteLine($"[SignalR] Client ngắt kết nối: {Context.ConnectionId}");

            if (_connectionTables.TryRemove(Context.ConnectionId, out int maBan))
            {
                // Chỉ giải phóng nếu không còn kết nối nào khác ở bàn này và bàn chưa đặt món
                if (!_connectionTables.Values.Contains(maBan))
                {
                    using var scope = _scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();

                    var table = await db.Bans.FindAsync(maBan);
                    if (table != null && table.TrangThai == TableStatus.DangPhucVu)
                    {
                        bool hasActiveOrder = await db.HoaDons.AnyAsync(h =>
                            h.MaBan == maBan &&
                            h.TrangThaiDon != OrderStatus.DaThanhToan &&
                            h.TrangThaiDon != OrderStatus.DaHuy);

                        if (!hasActiveOrder)
                        {
                            table.TrangThai = TableStatus.Trong;
                            await db.SaveChangesAsync();

                            await Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                            {
                                MaBan = table.MaBan,
                                TenBan = table.TenBan,
                                TrangThai = table.TrangThai
                            });

                            Console.WriteLine($"[SignalR] Tự động giải phóng {table.TenBan} (chưa có đơn) do Client ngắt kết nối.");
                        }
                    }
                }
            }

            await base.OnDisconnectedAsync(exception);
        }
    }
}