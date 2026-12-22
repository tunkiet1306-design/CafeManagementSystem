using CafeServer.Data;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Data;

namespace CafeServer.Hubs
{
    [Authorize]
    public class CafeHub : Hub
    {
        // Lưu ánh xạ ConnectionId -> MaBan để phát hiện Client 1 tắt ngang hoặc rớt mạng
        private static readonly ConcurrentDictionary<string, int> _connectionTables = new();
        private static readonly ConcurrentDictionary<int, CancellationTokenSource> _pendingReleaseTimers = new();
        private static readonly ConcurrentDictionary<string, Action> _connectionAborters = new();
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly TableSessionRegistry _tableSessions;
        private readonly StaffPresenceRegistry _staffPresence;

        public static void AbortConnections(IEnumerable<string> connectionIds)
        {
            foreach (string cid in connectionIds)
            {
                if (_connectionAborters.TryRemove(cid, out var abort))
                {
                    try { abort(); }
                    catch { }
                }
            }
        }

        public static bool HasActiveConnectionOnTable(int maBan)
            => _connectionTables.Values.Contains(maBan);

        public static bool IsTableInReconnectGrace(int maBan)
            => _pendingReleaseTimers.ContainsKey(maBan);

        private static void CancelPendingRelease(int maBan)
        {
            if (_pendingReleaseTimers.TryRemove(maBan, out var cts))
            {
                try { cts.Cancel(); }
                catch { }
                cts.Dispose();
            }
        }

        public static void MoveTableConnections(int fromMaBan, int toMaBan)
        {
            CancelPendingRelease(fromMaBan);
            CancelPendingRelease(toMaBan);
            foreach (var kv in _connectionTables.ToArray())
            {
                if (kv.Value == fromMaBan)
                    _connectionTables.TryUpdate(kv.Key, toMaBan, fromMaBan);
            }
        }

        public static void ClearTableConnections(int maBan)
        {
            CancelPendingRelease(maBan);
            foreach (var kv in _connectionTables.ToArray())
            {
                if (kv.Value == maBan)
                    _connectionTables.TryRemove(kv.Key, out _);
            }
        }

        public CafeHub(IServiceScopeFactory scopeFactory, TableSessionRegistry tableSessions, StaffPresenceRegistry staffPresence)
        {
            _scopeFactory = scopeFactory;
            _tableSessions = tableSessions;
            _staffPresence = staffPresence;
        }

        public async Task JoinRoleGroup(string groupName)
        {
            if (groupName == SignalREvents.GroupQuanLy)
            {
                if (!(Context.User?.IsInRole("1") == true || Context.User?.IsInRole("2") == true))
                    throw new HubException("Bạn không có quyền tham gia kênh Quản lý/Thu ngân.");
            }
            else if (groupName == SignalREvents.GroupKDS)
            {
                if (!(Context.User?.IsInRole("1") == true || Context.User?.IsInRole("3") == true))
                    throw new HubException("Bạn không có quyền tham gia kênh Pha chế (KDS).");
            }
            else if (groupName != SignalREvents.GroupKhachHang)
            {
                throw new HubException("Nhóm SignalR không hợp lệ hoặc không được phép tham gia trực tiếp.");
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
            Console.WriteLine($"[SignalR] Connection {Context.ConnectionId} đã vào nhóm {groupName}");
        }

        public async Task LeaveRoleGroup(string groupName)
        {
            if (groupName is SignalREvents.GroupQuanLy or SignalREvents.GroupKDS or SignalREvents.GroupKhachHang)
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
                Console.WriteLine($"[SignalR] Connection {Context.ConnectionId} đã rời nhóm {groupName}");
            }
        }

        public async Task JoinTableGroup(int maBan)
        {
            CancelPendingRelease(maBan);

            bool isStaff = CallerClaimsHelper.IsStaff(Context.User);
            int? callerId = CallerClaimsHelper.GetUserId(Context.User);
            if (!isStaff)
            {
                if (callerId == null || callerId <= 0)
                    throw new HubException("Phiên đăng nhập không hợp lệ.");

                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
                Ban? transitionedTable = null;

                var strategy = db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    transitionedTable = null;
                    await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var table = await db.Bans
                            .FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {maBan}")
                            .FirstOrDefaultAsync();
                        if (table == null)
                        {
                            await tx.RollbackAsync();
                            throw new HubException("Không tìm thấy bàn.");
                        }

                        if (await _tableSessions.HasDifferentOwnerAsync(db, maBan, callerId.Value))
                        {
                            await tx.RollbackAsync();
                            throw new HubException("Bàn này đang phục vụ khách hàng khác.");
                        }

                        if (table.TrangThai == TableStatus.Trong)
                        {
                            table.TrangThai = TableStatus.DangPhucVu;
                            await db.SaveChangesAsync();
                            transitionedTable = table;
                        }

                        await tx.CommitAsync();
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });

                _tableSessions.SetOwner(maBan, callerId.Value, preserveExistingStart: true);
                if (transitionedTable != null)
                {
                    await Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                    {
                        MaBan = transitionedTable.MaBan,
                        TenBan = transitionedTable.TenBan,
                        TrangThai = transitionedTable.TrangThai
                    });
                }
            }

            _connectionTables[Context.ConnectionId] = maBan;
            await Groups.AddToGroupAsync(Context.ConnectionId, SignalREvents.TableGroup(maBan));
            Console.WriteLine($"[SignalR] Connection {Context.ConnectionId} đã vào nhóm {SignalREvents.TableGroup(maBan)}");
        }

        public async Task LeaveTableGroup(int maBan)
        {
            if (_connectionTables.TryGetValue(Context.ConnectionId, out int currentBan) && currentBan == maBan)
                _connectionTables.TryRemove(Context.ConnectionId, out _);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, SignalREvents.TableGroup(maBan));
        }

        public async Task Ping(string clientName)
        {
            await Clients.Caller.SendAsync("Pong", $"Server nhận kết nối từ {clientName} lúc {DateTime.Now:HH:mm:ss}");
        }

        public override async Task OnConnectedAsync()
        {
            Console.WriteLine($"[SignalR] Client kết nối: {Context.ConnectionId}");
            _connectionAborters[Context.ConnectionId] = Context.Abort;

            if (CallerClaimsHelper.IsStaff(Context.User) && CallerClaimsHelper.GetUserId(Context.User) is int maNV)
            {
                bool becameOnline = _staffPresence.MarkConnected(maNV, Context.ConnectionId);
                if (becameOnline)
                {
                    await BroadcastStaffPresenceAsync(maNV, isOnline: true);
                }
            }
            else if (!CallerClaimsHelper.IsStaff(Context.User) && CallerClaimsHelper.GetUserId(Context.User) is int maKH && maKH > 0)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, SignalREvents.CustomerGroup(maKH));
            }

            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            Console.WriteLine($"[SignalR] Client ngắt kết nối: {Context.ConnectionId}");
            _connectionAborters.TryRemove(Context.ConnectionId, out _);

            if (_staffPresence.MarkDisconnected(Context.ConnectionId, out int disconnectedStaffId))
            {
                await BroadcastStaffPresenceAsync(disconnectedStaffId, isOnline: false);
            }

            if (_connectionTables.TryRemove(Context.ConnectionId, out int maBan) && !HasActiveConnectionOnTable(maBan))
            {
                // Chờ 15s grace period trước khi giải phóng bàn chưa có đơn để tránh rớt mạng thoáng qua
                CancelPendingRelease(maBan);
                var delayCts = new CancellationTokenSource();
                _pendingReleaseTimers[maBan] = delayCts;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(15), delayCts.Token);
                        if (delayCts.IsCancellationRequested || HasActiveConnectionOnTable(maBan))
                            return;

                        using var scope = _scopeFactory.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
                        var hubContext = scope.ServiceProvider.GetRequiredService<IHubContext<CafeHub>>();

                        Ban? releasedTable = null;
                        var strategy = db.Database.CreateExecutionStrategy();
                        await strategy.ExecuteAsync(async () =>
                        {
                            db.ChangeTracker.Clear();
                            releasedTable = null;
                            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                            try
                            {
                                var table = await db.Bans
                                    .FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {maBan}")
                                    .FirstOrDefaultAsync();
                                if (table != null && table.TrangThai == TableStatus.DangPhucVu)
                                {
                                    bool hasActiveOrder = await db.HoaDons.AnyAsync(h =>
                                        h.MaBan == maBan &&
                                        h.TrangThaiDon != OrderStatus.DaThanhToan &&
                                        h.TrangThaiDon != OrderStatus.DaHuy);

                                    if (!hasActiveOrder && !HasActiveConnectionOnTable(maBan))
                                    {
                                        table.TrangThai = TableStatus.Trong;
                                        await db.SaveChangesAsync();
                                        releasedTable = table;
                                    }
                                }
                                await tx.CommitAsync();
                            }
                            catch
                            {
                                await tx.RollbackAsync();
                                throw;
                            }
                        });

                        if (releasedTable != null)
                        {
                            _tableSessions.RemoveTable(maBan);

                            await hubContext.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                            {
                                MaBan = releasedTable.MaBan,
                                TenBan = releasedTable.TenBan,
                                TrangThai = releasedTable.TrangThai
                            });

                            Console.WriteLine($"[SignalR] Tự động giải phóng {releasedTable.TenBan} sau 15s grace period (chưa có đơn).");
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // Khách đã kết nối lại trong grace period
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[SignalR] Lỗi tự động giải phóng bàn {maBan}: {ex.Message}");
                    }
                    finally
                    {
                        if (_pendingReleaseTimers.TryGetValue(maBan, out var current) && ReferenceEquals(current, delayCts))
                            _pendingReleaseTimers.TryRemove(maBan, out _);
                        delayCts.Dispose();
                    }
                });
            }

            await base.OnDisconnectedAsync(exception);
        }

        private async Task BroadcastStaffPresenceAsync(int maNV, bool isOnline)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
                var hubContext = scope.ServiceProvider.GetRequiredService<IHubContext<CafeHub>>();

                var nv = await db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV);
                if (nv == null) return;

                DateTime today = DateTime.Today;
                bool isInShift = await db.ChamCongCas.AsNoTracking()
                    .AnyAsync(c => c.MaNV == maNV && c.ThoiGianCheckOut == null && c.NgayLam >= today);

                await hubContext.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                {
                    MaNV = nv.MaNV,
                    HoTen = nv.HoTen,
                    TrangThai = nv.TrangThai,
                    IsOnline = isOnline,
                    IsInShift = isInShift,
                    ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, isOnline, isInShift),
                    EventMessage = null,
                    Timestamp = DateTime.Now
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SignalR] Lỗi đồng bộ trạng thái nhân viên #{maNV}: {ex.Message}");
            }
        }
    }
}