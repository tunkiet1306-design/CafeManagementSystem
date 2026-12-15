using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class TablesController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly VnPayService _vnPay;

        public TablesController(CafeDbContext db, IHubContext<CafeHub> hub, VnPayService vnPay)
        {
            _db = db;
            _hub = hub;
            _vnPay = vnPay;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var activeOrders = await _db.HoaDons
                .Where(h => h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .OrderByDescending(h => h.NgayLap)
                .Select(h => new { h.MaBan, h.MaKH })
                .ToListAsync();

            var activeTableSet = activeOrders.Select(x => x.MaBan).ToHashSet();
            var ownerMap = activeOrders
                .Where(x => x.MaKH != null)
                .GroupBy(x => x.MaBan)
                .ToDictionary(g => g.Key, g => g.First().MaKH);

            var rawTables = await _db.Bans.OrderBy(b => b.MaBan).ToListAsync();

            // Tự động phục hồi bàn kẹt trạng thái (không có đơn hoạt động & không có khách đang kết nối)
            var healed = new List<Ban>();
            foreach (var b in rawTables)
            {
                if (b.TrangThai != TableStatus.Trong
                    && !activeTableSet.Contains(b.MaBan)
                    && !CafeHub.HasActiveConnectionOnTable(b.MaBan))
                {
                    b.TrangThai = TableStatus.Trong;
                    healed.Add(b);
                }
            }
            if (healed.Count > 0)
            {
                await _db.SaveChangesAsync();
                foreach (var b in healed)
                    await BroadcastTableStatusAsync(b);
            }

            var tables = rawTables.Select(b => new TableDto
            {
                MaBan = b.MaBan,
                TenBan = b.TenBan,
                TrangThai = b.TrangThai,
                ActiveCustomerId = b.TrangThai == TableStatus.Trong
                    ? null
                    : ownerMap.GetValueOrDefault(b.MaBan)
            }).ToList();

            return Ok(ApiResponse<List<TableDto>>.Ok(tables));
        }

        // Tìm bàn đang có đơn chưa thanh toán của chính khách hàng để tự động quay lại phiên sau khi đăng nhập lại
        [HttpGet("active-for-customer/{maKH}")]
        public async Task<IActionResult> GetActiveTableForCustomer(int maKH)
        {
            var activeOrder = await _db.HoaDons
                .Include(h => h.Ban)
                .Where(h => h.MaKH == maKH
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .OrderByDescending(h => h.NgayLap)
                .FirstOrDefaultAsync();

            if (activeOrder?.Ban == null)
                return Ok(ApiResponse<TableDto?>.Ok(null, "Khách chưa có bàn đang phục vụ."));

            return Ok(ApiResponse<TableDto?>.Ok(new TableDto
            {
                MaBan = activeOrder.Ban.MaBan,
                TenBan = activeOrder.Ban.TenBan,
                TrangThai = activeOrder.Ban.TrangThai,
                ActiveCustomerId = maKH
            }));
        }

        // UC12: Tổng quan sơ đồ bàn giàu thông tin cho màn hình Quản lý / Thu ngân (Client 2)
        [HttpGet("overview")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> GetOverview()
        {
            var tables = await _db.Bans.OrderBy(b => b.MaBan).ToListAsync();

            var activeOrders = await _db.HoaDons
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons)
                .Where(h => h.TrangThaiDon != OrderStatus.DaThanhToan && h.TrangThaiDon != OrderStatus.DaHuy)
                .ToListAsync();

            var activeTableSet = activeOrders.Select(o => o.MaBan).ToHashSet();
            var healed = new List<Ban>();
            foreach (var b in tables)
            {
                if (b.TrangThai != TableStatus.Trong
                    && !activeTableSet.Contains(b.MaBan)
                    && !CafeHub.HasActiveConnectionOnTable(b.MaBan))
                {
                    b.TrangThai = TableStatus.Trong;
                    healed.Add(b);
                }
            }
            if (healed.Count > 0)
            {
                await _db.SaveChangesAsync();
                foreach (var b in healed)
                    await BroadcastTableStatusAsync(b);
            }

            var pendingSupports = await _db.YeuCauHoTros
                .Where(y => y.TrangThai == "ChoXuLy")
                .GroupBy(y => y.MaBan)
                .Select(g => new { MaBan = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.MaBan, x => x.Count);

            var result = tables.Select(b =>
            {
                var tableOrders = activeOrders.Where(o => o.MaBan == b.MaBan).ToList();
                var customer = tableOrders.Select(o => o.KhachHang).FirstOrDefault(k => k != null);
                decimal total = tableOrders.SelectMany(o => o.ChiTietHoaDons).Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);

                return new TableOverviewDto
                {
                    MaBan = b.MaBan,
                    TenBan = b.TenBan,
                    TrangThai = b.TrangThai,
                    ActiveOrderCount = tableOrders.Count,
                    PendingApprovalCount = tableOrders.Count(o => o.TrangThaiDon == OrderStatus.ChoXacNhan),
                    PendingSupportCount = pendingSupports.GetValueOrDefault(b.MaBan, 0),
                    CurrentTotal = total,
                    CustomerName = customer?.TenKH,
                    ActiveOrderIds = tableOrders.Select(o => o.MaHD).ToList()
                };
            }).ToList();

            return Ok(ApiResponse<List<TableOverviewDto>>.Ok(result));
        }

        // UC05: Chọn bàn với Row-Level Lock chống xung đột dữ liệu
        [HttpPost("select")]
        public async Task<IActionResult> SelectTable([FromBody] SelectTableRequest req)
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                return await strategy.ExecuteAsync<IActionResult>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var table = await _db.Bans
                            .FromSqlRaw("SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {0}", req.MaBan)
                            .FirstOrDefaultAsync();

                        if (table == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<TableDto>.Fail("Không tìm thấy bàn này."));
                        }

                        if (table.TrangThai != TableStatus.Trong)
                        {
                            // Kiểm tra xem bàn còn đơn hoạt động hay kết nối nào không
                            bool hasAnyActiveOrder = await _db.HoaDons.AnyAsync(h =>
                                h.MaBan == table.MaBan &&
                                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                                h.TrangThaiDon != OrderStatus.DaHuy);

                            if (!hasAnyActiveOrder && !CafeHub.HasActiveConnectionOnTable(table.MaBan))
                            {
                                // Bàn bị kẹt từ phiên trước (đơn đã hủy hết) -> cho phép chiếm lại sạch sẽ
                                table.TrangThai = TableStatus.DangPhucVu;
                                await _db.SaveChangesAsync();
                                await tx.CommitAsync();
                                await BroadcastTableStatusAsync(table);
                                return Ok(ApiResponse<TableDto>.Ok(new TableDto
                                {
                                    MaBan = table.MaBan,
                                    TenBan = table.TenBan,
                                    TrangThai = table.TrangThai,
                                    ActiveCustomerId = req.MaKH
                                }, $"Bạn đã chọn {table.TenBan} thành công!"));
                            }

                            // Cho phép chính khách hàng đã đặt đơn tại bàn này quay lại phiên theo dõi đơn / thanh toán
                            bool isOwnActiveTable = req.MaKH > 0 && await _db.HoaDons.AnyAsync(h =>
                                h.MaBan == table.MaBan &&
                                h.MaKH == req.MaKH &&
                                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                                h.TrangThaiDon != OrderStatus.DaHuy);

                            if (isOwnActiveTable)
                            {
                                await tx.CommitAsync();
                                return Ok(ApiResponse<TableDto>.Ok(new TableDto
                                {
                                    MaBan = table.MaBan,
                                    TenBan = table.TenBan,
                                    TrangThai = table.TrangThai,
                                    ActiveCustomerId = req.MaKH
                                }, $"Chào mừng quay lại {table.TenBan}!"));
                            }

                            await tx.RollbackAsync();
                            return Conflict(ApiResponse<TableDto>.Fail($"{table.TenBan} vừa có khách hàng khác chọn (Xung đột dữ liệu). Vui lòng chọn bàn trống khác!"));
                        }

                        table.TrangThai = TableStatus.DangPhucVu;
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        await BroadcastTableStatusAsync(table);

                        return Ok(ApiResponse<TableDto>.Ok(new TableDto
                        {
                            MaBan = table.MaBan,
                            TenBan = table.TenBan,
                            TrangThai = table.TrangThai,
                            ActiveCustomerId = req.MaKH
                        }, $"Bạn đã chọn {table.TenBan} thành công!"));
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ApiResponse<TableDto>.Fail($"Lỗi xử lý chọn bàn: {ex.Message}"));
            }
        }

        // Giải phóng bàn (Khách tự rời khi chưa có đơn; Quản lý/Thu ngân có thể ép giải phóng & kick khách ngay cả khi có đơn)
        [HttpPost("release/{maBan}")]
        public async Task<IActionResult> ReleaseTable(int maBan, [FromQuery] bool force = false)
        {
            bool isStaff = User.IsInRole("1") || User.IsInRole("2");
            var cancelledOrderIds = new List<int>();
            Ban? releasedTable = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                var actionResult = await strategy.ExecuteAsync<IActionResult?>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    cancelledOrderIds.Clear();
                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var table = await _db.Bans
                            .FromSqlRaw("SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {0}", maBan)
                            .FirstOrDefaultAsync();

                        if (table == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn."));
                        }

                        var activeOrders = await _db.HoaDons
                            .Include(h => h.ChiTietHoaDons)
                            .Where(h => h.MaBan == maBan
                                        && h.TrangThaiDon != OrderStatus.DaThanhToan
                                        && h.TrangThaiDon != OrderStatus.DaHuy)
                            .ToListAsync();

                        if (activeOrders.Count > 0)
                        {
                            if (!isStaff || !force)
                            {
                                await tx.RollbackAsync();
                                return BadRequest(ApiResponse<string>.Fail("Bàn đang có đơn hàng chưa thanh toán, không thể giải phóng bàn lúc này."));
                            }

                            // Quản lý ép giải phóng bàn: hủy đơn chưa thanh toán + hoàn kho cho đơn Đang pha chế
                            foreach (var hd in activeOrders)
                            {
                                if (hd.TrangThaiDon == OrderStatus.DangPhaChe)
                                {
                                    await RefundIngredientsInternalAsync(hd.ChiTietHoaDons);
                                }
                                hd.TrangThaiDon = OrderStatus.DaHuy;
                                hd.DaPhaCheXong = true;
                                cancelledOrderIds.Add(hd.MaHD);
                            }
                        }

                        var pendingSupports = await _db.YeuCauHoTros
                            .Where(y => y.MaBan == maBan && y.TrangThai == "ChoXuLy")
                            .ToListAsync();
                        foreach (var yc in pendingSupports)
                            yc.TrangThai = "DaXuLy";

                        table.TrangThai = TableStatus.Trong;
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();
                        releasedTable = table;
                        return null;
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });

                if (actionResult != null)
                    return actionResult;
            }
            catch (Exception ex)
            {
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi giải phóng bàn: {ex.Message}"));
            }

            if (releasedTable == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn."));

            _vnPay.RemovePendingSessionsForTable(maBan);
            CafeHub.ClearTableConnections(maBan);
            await BroadcastTableStatusAsync(releasedTable);

            foreach (int maHD in cancelledOrderIds)
            {
                var evt = new OrderStatusChangedEvent
                {
                    MaHD = maHD,
                    MaBan = maBan,
                    TrangThaiDon = OrderStatus.DaHuy,
                    DaPhaCheXong = true,
                    Message = $"Quầy đã giải phóng {releasedTable.TenBan} và hủy đơn #{maHD}."
                };
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            }

            // Nếu Quản lý/Thu ngân giải phóng (kick) bàn -> báo trực tiếp cho Client Khách đang ngồi bàn đó thoát về màn Chọn bàn
            if (isStaff)
            {
                await _hub.Clients.Group(SignalREvents.TableGroup(maBan)).SendAsync(SignalREvents.NotifyTableSessionEnded, new TableSessionEndedEvent
                {
                    MaBan = releasedTable.MaBan,
                    TenBan = releasedTable.TenBan,
                    Reason = cancelledOrderIds.Count > 0
                        ? $"Quầy đã giải phóng {releasedTable.TenBan} và hủy {cancelledOrderIds.Count} đơn chưa thanh toán. Vui lòng chọn bàn khác hoặc liên hệ nhân viên."
                        : $"Quầy đã giải phóng {releasedTable.TenBan}. Phiên đặt món tại bàn này đã kết thúc."
                });
            }

            string okMsg = cancelledOrderIds.Count > 0
                ? $"Đã giải phóng {releasedTable.TenBan}, hủy {cancelledOrderIds.Count} đơn chưa thanh toán (đã hoàn kho) và đóng phiên khách hàng!"
                : $"Đã giải phóng {releasedTable.TenBan}.";
            return Ok(ApiResponse<string>.Ok("OK", okMsg));
        }

        // UC12: Chuyển bàn (từ bàn đang phục vụ sang bàn Trống)
        [HttpPost("transfer")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> TransferTable([FromBody] TransferTableRequest req)
        {
            if (req.FromMaBan == req.ToMaBan)
                return BadRequest(ApiResponse<string>.Fail("Bàn nguồn và bàn đích không được trùng nhau."));

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                return await strategy.ExecuteAsync<IActionResult>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var (fromTable, toTable) = await LockTablePairAsync(req.FromMaBan, req.ToMaBan);
                        if (fromTable == null || toTable == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn nguồn hoặc bàn đích."));
                        }

                        if (fromTable.TrangThai == TableStatus.Trong)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<string>.Fail($"{fromTable.TenBan} hiện đang trống, không thể chuyển."));
                        }

                        if (toTable.TrangThai != TableStatus.Trong)
                        {
                            await tx.RollbackAsync();
                            return Conflict(ApiResponse<string>.Fail($"{toTable.TenBan} hiện đang có khách (không phải Trống), không thể chuyển sang!"));
                        }

                        var activeOrders = await _db.HoaDons
                            .Where(h => h.MaBan == fromTable.MaBan
                                        && h.TrangThaiDon != OrderStatus.DaThanhToan
                                        && h.TrangThaiDon != OrderStatus.DaHuy)
                            .ToListAsync();

                        foreach (var hd in activeOrders)
                            hd.MaBan = toTable.MaBan;

                        var pendingSupports = await _db.YeuCauHoTros
                            .Where(y => y.MaBan == fromTable.MaBan && y.TrangThai == "ChoXuLy")
                            .ToListAsync();
                        foreach (var yc in pendingSupports)
                            yc.MaBan = toTable.MaBan;

                        toTable.TrangThai = fromTable.TrangThai;
                        fromTable.TrangThai = TableStatus.Trong;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        _vnPay.TransferPendingSessions(fromTable.MaBan, toTable.MaBan);
                        CafeHub.MoveTableConnections(fromTable.MaBan, toTable.MaBan);

                        await BroadcastTableStatusAsync(fromTable);
                        await BroadcastTableStatusAsync(toTable);

                        var transferEvt = new TableTransferredEvent
                        {
                            FromMaBan = fromTable.MaBan,
                            FromTenBan = fromTable.TenBan,
                            ToMaBan = toTable.MaBan,
                            ToTenBan = toTable.TenBan,
                            IsMerge = false,
                            Message = $"Quầy đã chuyển phiên của bạn từ {fromTable.TenBan} sang {toTable.TenBan}!"
                        };
                        await _hub.Clients.Group(SignalREvents.TableGroup(fromTable.MaBan)).SendAsync(SignalREvents.NotifyTableTransferred, transferEvt);
                        await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.NotifyTableTransferred, transferEvt);

                        Console.WriteLine($"[TABLE] Chuyen ban: {fromTable.TenBan} -> {toTable.TenBan} ({activeOrders.Count} don)");
                        return Ok(ApiResponse<string>.Ok("OK", $"Đã chuyển toàn bộ đơn từ {fromTable.TenBan} sang {toTable.TenBan} thành công!"));
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi chuyển bàn: {ex.Message}"));
            }
        }

        // UC12: Gộp bàn (gộp toàn bộ đơn từ bàn nguồn vào bàn đích đang có khách)
        [HttpPost("merge")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> MergeTables([FromBody] MergeTableRequest req)
        {
            if (req.FromMaBan == req.ToMaBan)
                return BadRequest(ApiResponse<string>.Fail("Vui lòng chọn 2 bàn khác nhau để gộp."));

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                return await strategy.ExecuteAsync<IActionResult>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var (fromTable, toTable) = await LockTablePairAsync(req.FromMaBan, req.ToMaBan);
                        if (fromTable == null || toTable == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn nguồn hoặc bàn đích."));
                        }

                        if (fromTable.TrangThai == TableStatus.Trong || toTable.TrangThai == TableStatus.Trong)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<string>.Fail("Cả 2 bàn gộp phải đang có khách (không ở trạng thái Trống)."));
                        }

                        var sourceOrders = await _db.HoaDons
                            .Where(h => h.MaBan == fromTable.MaBan
                                        && h.TrangThaiDon != OrderStatus.DaThanhToan
                                        && h.TrangThaiDon != OrderStatus.DaHuy)
                            .ToListAsync();

                        foreach (var hd in sourceOrders)
                            hd.MaBan = toTable.MaBan;

                        var pendingSupports = await _db.YeuCauHoTros
                            .Where(y => y.MaBan == fromTable.MaBan && y.TrangThai == "ChoXuLy")
                            .ToListAsync();
                        foreach (var yc in pendingSupports)
                            yc.MaBan = toTable.MaBan;

                        fromTable.TrangThai = TableStatus.Trong;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        _vnPay.TransferPendingSessions(fromTable.MaBan, toTable.MaBan);
                        CafeHub.MoveTableConnections(fromTable.MaBan, toTable.MaBan);

                        await BroadcastTableStatusAsync(fromTable);
                        await BroadcastTableStatusAsync(toTable);

                        var mergeEvt = new TableTransferredEvent
                        {
                            FromMaBan = fromTable.MaBan,
                            FromTenBan = fromTable.TenBan,
                            ToMaBan = toTable.MaBan,
                            ToTenBan = toTable.TenBan,
                            IsMerge = true,
                            Message = $"Quầy đã gộp {fromTable.TenBan} vào {toTable.TenBan}!"
                        };
                        await _hub.Clients.Group(SignalREvents.TableGroup(fromTable.MaBan)).SendAsync(SignalREvents.NotifyTableTransferred, mergeEvt);
                        await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.NotifyTableTransferred, mergeEvt);

                        Console.WriteLine($"[TABLE] Gop ban: {fromTable.TenBan} -> {toTable.TenBan} ({sourceOrders.Count} don)");
                        return Ok(ApiResponse<string>.Ok("OK", $"Đã gộp {fromTable.TenBan} vào {toTable.TenBan} và giải phóng {fromTable.TenBan}!"));
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi gộp bàn: {ex.Message}"));
            }
        }

        // UC12: Tách bàn (chuyển một số món sang một bàn Trống mới)
        [HttpPost("split-table")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> SplitTable([FromBody] SplitTableRequest req)
        {
            if (req.FromMaBan == req.ToMaBan)
                return BadRequest(ApiResponse<string>.Fail("Bàn đích phải khác bàn hiện tại."));

            if (req.Items == null || req.Items.Count == 0)
                return BadRequest(ApiResponse<string>.Fail("Vui lòng chọn ít nhất 1 món để tách sang bàn mới."));

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                return await strategy.ExecuteAsync<IActionResult>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var (fromTable, toTable) = await LockTablePairAsync(req.FromMaBan, req.ToMaBan);
                        if (fromTable == null || toTable == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn nguồn hoặc bàn đích."));
                        }

                        if (toTable.TrangThai != TableStatus.Trong)
                        {
                            await tx.RollbackAsync();
                            return Conflict(ApiResponse<string>.Fail($"{toTable.TenBan} hiện đang có khách, vui lòng chọn bàn Trống để tách!"));
                        }

                        var activeOrders = await _db.HoaDons
                            .Include(h => h.ChiTietHoaDons)
                            .Where(h => h.MaBan == fromTable.MaBan
                                        && h.TrangThaiDon != OrderStatus.DaThanhToan
                                        && h.TrangThaiDon != OrderStatus.DaHuy)
                            .OrderBy(h => h.NgayLap)
                            .ToListAsync();

                        if (activeOrders.Count == 0)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<string>.Fail($"{fromTable.TenBan} không có đơn hàng để tách."));
                        }

                        var lineMap = activeOrders.SelectMany(h => h.ChiTietHoaDons).ToDictionary(c => c.MaCTHD);
                        var grouped = req.Items
                            .GroupBy(i => i.MaCTHD)
                            .Select(g => new { MaCTHD = g.Key, Qty = g.Sum(x => x.SoLuongTach) })
                            .ToList();

                        if (grouped.Any(x => x.Qty <= 0))
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<string>.Fail("Số lượng tách phải lớn hơn 0."));
                        }

                        // Kiểm tra không tách vượt số lượng hiện có
                        foreach (var g in grouped)
                        {
                            if (!lineMap.TryGetValue(g.MaCTHD, out var src) || g.Qty > src.SoLuong)
                            {
                                await tx.RollbackAsync();
                                return BadRequest(ApiResponse<string>.Fail($"Số lượng tách cho chi tiết #{g.MaCTHD} không hợp lệ."));
                            }
                        }

                        // Lấy trạng thái đơn đại diện từ món đầu tiên
                        var firstOrder = activeOrders.First(o => o.ChiTietHoaDons.Any(c => c.MaCTHD == grouped[0].MaCTHD));
                        var newOrder = new HoaDon
                        {
                            NgayLap = DateTime.Now,
                            MaBan = toTable.MaBan,
                            MaKH = firstOrder.MaKH,
                            MaNV = firstOrder.MaNV,
                            TrangThaiDon = firstOrder.TrangThaiDon,
                            TienGiam = 0
                        };

                        decimal newTotal = 0;
                        foreach (var g in grouped)
                        {
                            var src = lineMap[g.MaCTHD];
                            newOrder.ChiTietHoaDons.Add(new ChiTietHoaDon
                            {
                                MaMon = src.MaMon,
                                SoLuong = g.Qty,
                                DonGia = src.DonGia,
                                GiaTopping = src.GiaTopping,
                                GhiChu = src.GhiChu
                            });
                            newTotal += (src.DonGia + src.GiaTopping) * g.Qty;

                            src.SoLuong -= g.Qty;
                            if (src.SoLuong <= 0)
                                _db.ChiTietHoaDons.Remove(src);
                        }

                        newOrder.TongTien = newTotal;
                        _db.HoaDons.Add(newOrder);

                        int remainingOrders = 0;
                        foreach (var oldOrder in activeOrders)
                        {
                            var rem = oldOrder.ChiTietHoaDons.Where(c => c.SoLuong > 0).ToList();
                            if (rem.Count == 0)
                            {
                                _db.HoaDons.Remove(oldOrder);
                            }
                            else
                            {
                                oldOrder.TongTien = rem.Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
                                remainingOrders++;
                            }
                        }

                        toTable.TrangThai = TableStatus.DangPhucVu;
                        if (remainingOrders == 0)
                            fromTable.TrangThai = TableStatus.Trong;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        await BroadcastTableStatusAsync(fromTable);
                        await BroadcastTableStatusAsync(toTable);

                        return Ok(ApiResponse<string>.Ok("OK", $"Đã tách {grouped.Sum(x => x.Qty)} món từ {fromTable.TenBan} sang {toTable.TenBan} (Đơn #{newOrder.MaHD})!"));
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi tách bàn: {ex.Message}"));
            }
        }

        // Khách bấm Yêu cầu thanh toán tiền mặt tại bàn -> Chuyển bàn sang màu Vàng & báo Quầy
        [HttpPost("request-payment/{maBan}")]
        public async Task<IActionResult> RequestPayment(int maBan)
        {
            var table = await _db.Bans.FindAsync(maBan);
            if (table == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn."));

            bool hasOrder = await _db.HoaDons.AnyAsync(h =>
                h.MaBan == maBan &&
                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                h.TrangThaiDon != OrderStatus.DaHuy);

            if (!hasOrder)
                return BadRequest(ApiResponse<string>.Fail("Bàn hiện chưa có đơn hàng nào cần thanh toán."));

            table.TrangThai = TableStatus.ChoThanhToan;

            var reqSupport = new YeuCauHoTro
            {
                MaBan = maBan,
                NoiDungYeuCau = "Yêu cầu thanh toán tiền mặt tại bàn",
                ThoiGianGui = DateTime.Now,
                TrangThai = "ChoXuLy"
            };
            _db.YeuCauHoTros.Add(reqSupport);
            await _db.SaveChangesAsync();

            await BroadcastTableStatusAsync(table);

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.NotifySupportRequest, new SupportRequestDto
            {
                MaYC = reqSupport.MaYC,
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                NoiDungYeuCau = reqSupport.NoiDungYeuCau,
                ThoiGianGui = reqSupport.ThoiGianGui,
                TrangThai = reqSupport.TrangThai
            });

            return Ok(ApiResponse<string>.Ok("OK", "Đã gửi yêu cầu thanh toán xuống quầy thu ngân. Nhân viên sẽ hỗ trợ ngay!"));
        }

        private async Task<(Ban? From, Ban? To)> LockTablePairAsync(int fromId, int toId)
        {
            int firstId = Math.Min(fromId, toId);
            int secondId = Math.Max(fromId, toId);

            var first = await _db.Bans
                .FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {firstId}")
                .FirstOrDefaultAsync();
            var second = await _db.Bans
                .FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {secondId}")
                .FirstOrDefaultAsync();

            return fromId == firstId ? (first, second) : (second, first);
        }

        private async Task RefundIngredientsInternalAsync(IEnumerable<ChiTietHoaDon> lines)
        {
            var lineList = lines.ToList();
            if (lineList.Count == 0) return;

            var needed = new Dictionary<int, decimal>();
            var monIds = lineList.Select(c => c.MaMon).Distinct().ToList();
            var recipes = await _db.CongThucDinhLuongs.Where(r => monIds.Contains(r.MaMon)).ToListAsync();
            var allToppings = await _db.Toppings.ToListAsync();
            var toppingRecipes = await _db.NguyenLieuToppings.ToListAsync();

            foreach (var line in lineList)
            {
                foreach (var r in recipes.Where(x => x.MaMon == line.MaMon))
                    needed[r.MaNL] = needed.GetValueOrDefault(r.MaNL) + (r.SoLuongCan * line.SoLuong);

                if (!string.IsNullOrWhiteSpace(line.GhiChu))
                {
                    var topPart = line.GhiChu.Split('|', StringSplitOptions.TrimEntries)
                        .FirstOrDefault(p => p.StartsWith("Topping:", StringComparison.OrdinalIgnoreCase));
                    if (topPart != null)
                    {
                        foreach (var name in topPart["Topping:".Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                        {
                            var tp = allToppings.FirstOrDefault(t => t.TenTopping.Equals(name, StringComparison.OrdinalIgnoreCase));
                            if (tp == null) continue;
                            foreach (var tr in toppingRecipes.Where(x => x.MaTopping == tp.MaTopping))
                                needed[tr.MaNL] = needed.GetValueOrDefault(tr.MaNL) + (tr.SoLuongCan * line.SoLuong);
                        }
                    }
                }
            }

            foreach (int maNL in needed.Keys.OrderBy(id => id))
            {
                var nl = await _db.NguyenLieus
                    .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {maNL}")
                    .FirstOrDefaultAsync();
                if (nl != null)
                    nl.SoLuongTon += needed[maNL];
            }
        }

        private Task BroadcastTableStatusAsync(Ban table)
        {
            return _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
            {
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                TrangThai = table.TrangThai
            });
        }
    }
}
