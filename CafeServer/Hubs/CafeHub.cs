using CafeServer.Data;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace CafeServer.Hubs
{
    [Authorize]
    public class CafeHub : Hub
    {
        // Lưu ánh xạ ConnectionId -> MaBan để phát hiện Client 1 tắt ngang hoặc rớt mạng
        private static readonly ConcurrentDictionary<string, int> _connectionTables = new();
        private readonly IServiceScopeFactory _scopeFactory;

        public static bool HasActiveConnectionOnTable(int maBan)
            => _connectionTables.Values.Contains(maBan);

        public static void MoveTableConnections(int fromMaBan, int toMaBan)
        {
            foreach (var kv in _connectionTables.ToArray())
            {
                if (kv.Value == fromMaBan)
                    _connectionTables.TryUpdate(kv.Key, toMaBan, fromMaBan);
            }
        }

        public static void ClearTableConnections(int maBan)
        {
            foreach (var kv in _connectionTables.ToArray())
            {
                if (kv.Value == maBan)
                    _connectionTables.TryRemove(kv.Key, out _);
            }
        }

        public CafeHub(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public async Task JoinRoleGroup(string groupName)
        {
            if (groupName == SignalREvents.GroupQuanLy && !(Context.User?.IsInRole("1") == true || Context.User?.IsInRole("2") == true))
                throw new HubException("Bạn không có quyền tham gia kênh Quản lý/Thu ngân.");

            if (groupName == SignalREvents.GroupKDS && !(Context.User?.IsInRole("1") == true || Context.User?.IsInRole("3") == true))
                throw new HubException("Bạn không có quyền tham gia kênh Pha chế (KDS).");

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
                    try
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
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[SignalR] Lỗi tự động giải phóng bàn {maBan}: {ex.Message}");
                    }
                }
            }

            await base.OnDisconnectedAsync(exception);
        }
    }
}