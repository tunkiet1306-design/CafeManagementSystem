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
    [Authorize(Roles = "1,3")]
    [Route("api/[controller]")]
    public class KdsController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly TableSessionRegistry _tableSessions;
        private readonly NotificationStoreService _notifications;

        public KdsController(
            CafeDbContext db,
            IHubContext<CafeHub> hub,
            TableSessionRegistry tableSessions,
            NotificationStoreService notifications)
        {
            _db = db;
            _hub = hub;
            _tableSessions = tableSessions;
            _notifications = notifications;
        }

        private Task SendToOrderCustomerAsync(int? maBan, int? maKH, string method, object payload)
        {
            if (maBan.HasValue)
                return _hub.Clients.Group(SignalREvents.TableGroup(maBan.Value)).SendAsync(method, payload);
            if (maKH.HasValue && maKH.Value > 0)
                return _hub.Clients.Group(SignalREvents.CustomerGroup(maKH.Value)).SendAsync(method, payload);
            return Task.CompletedTask;
        }

        // UC11: Hàng đợi pha chế FIFO — bao gồm cả đơn Đang pha chế lẫn đơn Quản lý đã thu tiền trước nhưng Barista chưa pha xong!
        [HttpGet("queue")]
        public async Task<IActionResult> GetQueue()
        {
            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons)
                    .ThenInclude(c => c.MonAn)
                        .ThenInclude(m => m!.DanhMuc)
                .Where(h => h.TrangThaiDon == OrderStatus.DangPhaChe
                            || (h.TrangThaiDon == OrderStatus.DaThanhToan && !h.DaPhaCheXong))
                .OrderBy(h => h.NgayLap)
                .ThenBy(h => h.MaHD)
                .ToListAsync();

            var result = orders.Select((h, idx) => MapKdsCard(h, idx)).ToList();
            return Ok(ApiResponse<List<KdsOrderCardDto>>.Ok(result));
        }

        // Danh sách đơn Chờ xác nhận để Barista có thể duyệt trực tiếp ngay trên KDS
        [HttpGet("pending")]
        public async Task<IActionResult> GetPending()
        {
            int brewingCount = await _db.HoaDons.CountAsync(h =>
                h.TrangThaiDon == OrderStatus.DangPhaChe
                || (h.TrangThaiDon == OrderStatus.DaThanhToan && !h.DaPhaCheXong));

            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons)
                    .ThenInclude(c => c.MonAn)
                        .ThenInclude(m => m!.DanhMuc)
                .Where(h => h.TrangThaiDon == OrderStatus.ChoXacNhan)
                .OrderBy(h => h.NgayLap)
                .ThenBy(h => h.MaHD)
                .ToListAsync();

            var result = orders.Select((h, idx) => MapKdsCard(h, brewingCount + idx)).ToList();
            return Ok(ApiResponse<List<KdsOrderCardDto>>.Ok(result));
        }

        // UC11: Barista bấm hoàn thành pha chế — hỗ trợ cả trường hợp Quản lý đã thanh toán trước mà Barista mới pha xong!
        [HttpPost("complete/{maHD}")]
        public async Task<IActionResult> CompleteOrder(int maHD)
        {
            OrderStatusChangedEvent? evt = null;
            bool alreadyDone = false;
            string tenBan = string.Empty;
            int? customerId = null;
            bool wasAlreadyPaid = false;
            IActionResult? earlyResult = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    evt = null;
                    alreadyDone = false;
                    earlyResult = null;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var lockedHd = await _db.HoaDons
                            .FromSqlInterpolated($"SELECT * FROM HOADON WITH (UPDLOCK, ROWLOCK) WHERE MaHD = {maHD}")
                            .FirstOrDefaultAsync();
                        if (lockedHd == null)
                        {
                            await tx.RollbackAsync();
                            earlyResult = NotFound(ApiResponse<OrderStatusChangedEvent>.Fail("Không tìm thấy đơn hàng."));
                            return;
                        }

                        var hd = await _db.HoaDons
                            .Include(h => h.Ban)
                            .FirstOrDefaultAsync(h => h.MaHD == maHD) ?? lockedHd;

                        tenBan = hd.LoaiDon == OrderTypes.MangVe || !hd.MaBan.HasValue
                            ? "Mang về"
                            : (hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}");
                        customerId = hd.MaKH;

                        // Nếu đơn đã hoàn thành/hủy trước đó -> trả OK nhẹ nhàng để KDS tự dọn thẻ, không bị kẹt
                        if (hd.DaPhaCheXong || hd.TrangThaiDon == OrderStatus.DaHoanThanh || hd.TrangThaiDon == OrderStatus.DaHuy)
                        {
                            await tx.CommitAsync();
                            alreadyDone = true;
                            evt = new OrderStatusChangedEvent
                            {
                                MaHD = hd.MaHD,
                                MaBan = hd.MaBan,
                                MaKH = hd.MaKH,
                                LoaiDon = hd.LoaiDon,
                                TrangThaiDon = hd.TrangThaiDon,
                                DaPhaCheXong = true,
                                Message = $"Đơn #{hd.MaHD} ({tenBan}) đã được hoàn tất trước đó."
                            };
                            return;
                        }

                        if (hd.TrangThaiDon != OrderStatus.DangPhaChe && hd.TrangThaiDon != OrderStatus.DaThanhToan)
                        {
                            await tx.RollbackAsync();
                            earlyResult = BadRequest(ApiResponse<OrderStatusChangedEvent>.Fail(
                                $"Đơn #{maHD} hiện đang ở trạng thái '{hd.TrangThaiDon}', cần duyệt đơn trước khi hoàn thành pha chế."));
                            return;
                        }

                        wasAlreadyPaid = hd.TrangThaiDon == OrderStatus.DaThanhToan;
                        hd.DaPhaCheXong = true;
                        if (!wasAlreadyPaid)
                            hd.TrangThaiDon = OrderStatus.DaHoanThanh;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        evt = new OrderStatusChangedEvent
                        {
                            MaHD = hd.MaHD,
                            MaBan = hd.MaBan,
                            MaKH = hd.MaKH,
                            LoaiDon = hd.LoaiDon,
                            TrangThaiDon = hd.TrangThaiDon,
                            DaPhaCheXong = true,
                            Message = wasAlreadyPaid
                                ? $"Đơn #{hd.MaHD} ({tenBan}) đã pha chế xong (khách đã thanh toán trước)!"
                                : $"Đơn #{hd.MaHD} ({tenBan}) đã pha chế xong, sẵn sàng phục vụ!"
                        };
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
                return StatusCode(500, ApiResponse<OrderStatusChangedEvent>.Fail($"Lỗi hoàn thành đơn: {ex.Message}"));
            }

            if (earlyResult != null)
                return earlyResult;
            if (evt == null)
                return NotFound(ApiResponse<OrderStatusChangedEvent>.Fail("Không tìm thấy đơn hàng."));

            if (alreadyDone)
            {
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                return Ok(ApiResponse<OrderStatusChangedEvent>.Ok(evt, evt.Message));
            }

            await SendToOrderCustomerAsync(evt.MaBan, customerId, SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS)
                .SendAsync(SignalREvents.UpdateOrderStatus, evt);

            await _notifications.SaveAsync("QuanLy", "Pha chế hoàn tất", evt.Message, "Success", evt.MaBan.HasValue ? "tables" : "orders");
            if (customerId.HasValue && customerId.Value > 0)
                await _notifications.SaveAsync("Customer", $"Đơn #{evt.MaHD} đã pha xong", evt.Message, "Success", "track", customerId.Value);

            Console.WriteLine($"[KDS] Don #{evt.MaHD} ({tenBan}) da hoan thanh pha che (AlreadyPaid={wasAlreadyPaid}).");
            return Ok(ApiResponse<OrderStatusChangedEvent>.Ok(evt, evt.Message));
        }

        // Cập nhật / gia hạn thời gian dự kiến làm món (ETA) và đồng bộ realtime về Khách & Quầy
        [HttpPost("eta/{maHD}")]
        [Authorize(Roles = "1,2,3")]
        public async Task<IActionResult> UpdateOrderEta(int maHD, [FromBody] UpdateOrderEtaRequest req)
        {
            if (req.ThoiGianDuKienPhut < 1 || req.ThoiGianDuKienPhut > 120)
                return BadRequest(ApiResponse<OrderStatusChangedEvent>.Fail("Thời gian dự kiến phải từ 1 đến 120 phút."));

            var hd = await _db.HoaDons.Include(h => h.Ban).FirstOrDefaultAsync(h => h.MaHD == maHD);
            if (hd == null)
                return NotFound(ApiResponse<OrderStatusChangedEvent>.Fail("Không tìm thấy đơn hàng."));

            if (hd.TrangThaiDon == OrderStatus.DaHuy || hd.DaPhaCheXong)
                return BadRequest(ApiResponse<OrderStatusChangedEvent>.Fail($"Đơn #{maHD} đã hủy hoặc đã pha chế xong, không thể cập nhật ETA."));

            hd.ThoiGianDuKienPhut = req.ThoiGianDuKienPhut;
            await _db.SaveChangesAsync();

            DateTime readyAt = hd.NgayLap.AddMinutes(req.ThoiGianDuKienPhut);
            var evt = new OrderStatusChangedEvent
            {
                MaHD = hd.MaHD,
                MaBan = hd.MaBan,
                MaKH = hd.MaKH,
                LoaiDon = hd.LoaiDon,
                TrangThaiDon = hd.TrangThaiDon,
                ThoiGianDuKienPhut = req.ThoiGianDuKienPhut,
                ThoiGianDuKienXong = readyAt,
                DaPhaCheXong = hd.DaPhaCheXong,
                Message = $"Pha chế cập nhật thời gian dự kiến đơn #{hd.MaHD}: ~{req.ThoiGianDuKienPhut} phút (xong khoảng {readyAt:HH:mm})."
            };

            await SendToOrderCustomerAsync(hd.MaBan, hd.MaKH, SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            if (hd.MaKH.HasValue && hd.MaKH.Value > 0)
                await _notifications.SaveAsync("Customer", $"Cập nhật đơn #{hd.MaHD}", evt.Message, "Info", "track", hd.MaKH.Value);

            return Ok(ApiResponse<OrderStatusChangedEvent>.Ok(evt, evt.Message));
        }

        // UC11 nâng cấp: Barista báo hết món -> Đánh dấu Hết hàng + TỰ ĐỘNG HỦY các đơn Chờ duyệt / Đang pha chế chứa món đó + Hoàn kho + Giải phóng bàn kẹt
        [HttpPost("out-of-stock/{maMon}")]
        public async Task<IActionResult> ReportOutOfStock(int maMon, [FromBody] ReportOutOfStockRequest? req = null)
        {
            MonAn? mon = null;
            var cancelledOrders = new List<(int MaHD, int? MaBan, int? MaKH, string LoaiDon, string TenBan)>();
            var autoReleasedTables = new List<Ban>();

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                var notFound = await strategy.ExecuteAsync<bool>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    cancelledOrders.Clear();
                    autoReleasedTables.Clear();

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        mon = await _db.MonAns.FindAsync(maMon);
                        if (mon == null)
                        {
                            await tx.RollbackAsync();
                            return true;
                        }

                        mon.TrangThai = "HetHang";

                        var affectedIds = await _db.HoaDons
                            .Where(h => (h.TrangThaiDon == OrderStatus.ChoXacNhan || h.TrangThaiDon == OrderStatus.DangPhaChe)
                                        && h.ChiTietHoaDons.Any(c => c.MaMon == maMon))
                            .OrderBy(h => h.MaHD)
                            .Select(h => h.MaHD)
                            .ToListAsync();

                        var affected = new List<HoaDon>();
                        foreach (int id in affectedIds)
                        {
                            var lockedOrder = await _db.HoaDons
                                .FromSqlInterpolated($"SELECT * FROM HOADON WITH (UPDLOCK, ROWLOCK) WHERE MaHD = {id}")
                                .FirstOrDefaultAsync();
                            if (lockedOrder == null) continue;
                            var loaded = await _db.HoaDons
                                .Include(h => h.Ban)
                                .Include(h => h.ChiTietHoaDons)
                                .FirstOrDefaultAsync(h => h.MaHD == id);
                            if (loaded != null && (loaded.TrangThaiDon == OrderStatus.ChoXacNhan || loaded.TrangThaiDon == OrderStatus.DangPhaChe))
                                affected.Add(loaded);
                        }

                        var affectedTableIds = new HashSet<int>();
                        foreach (var hd in affected)
                        {
                            if (hd.TrangThaiDon == OrderStatus.DangPhaChe)
                            {
                                await OrderIngredientHelper.RefundIngredientsAsync(_db, hd.ChiTietHoaDons);
                            }

                            hd.TrangThaiDon = OrderStatus.DaHuy;
                            hd.DaPhaCheXong = true;
                            if (hd.MaBan.HasValue)
                                affectedTableIds.Add(hd.MaBan.Value);
                            string label = hd.LoaiDon == OrderTypes.MangVe || !hd.MaBan.HasValue
                                ? "Mang về"
                                : (hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}");
                            cancelledOrders.Add((hd.MaHD, hd.MaBan, hd.MaKH, hd.LoaiDon, label));
                        }

                        await _db.SaveChangesAsync();

                        // Tự giải phóng các bàn không còn đơn hoạt động nào & không còn khách kết nối để không bị kẹt Đang phục vụ
                        foreach (int tableId in affectedTableIds)
                        {
                            bool stillHasActive = await _db.HoaDons.AnyAsync(h =>
                                h.MaBan == tableId &&
                                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                                h.TrangThaiDon != OrderStatus.DaHuy);

                            if (!stillHasActive && !CafeHub.HasActiveConnectionOnTable(tableId))
                            {
                                var tb = await _db.Bans.FindAsync(tableId);
                                if (tb != null && tb.TrangThai != TableStatus.Trong)
                                {
                                    tb.TrangThai = TableStatus.Trong;
                                    autoReleasedTables.Add(tb);
                                }
                            }
                        }

                        if (autoReleasedTables.Count > 0)
                            await _db.SaveChangesAsync();

                        await tx.CommitAsync();
                        return false;
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });

                if (notFound || mon == null)
                    return NotFound(ApiResponse<ItemOutOfStockEvent>.Fail("Không tìm thấy món ăn."));
            }
            catch (Exception ex)
            {
                return StatusCode(500, ApiResponse<ItemOutOfStockEvent>.Fail($"Lỗi báo hết món & tự hủy đơn: {ex.Message}"));
            }

            var first = cancelledOrders.FirstOrDefault();
            string reason = string.IsNullOrWhiteSpace(req?.LyDo) ? "" : $" ({req.LyDo.Trim()})";
            string affectedText = cancelledOrders.Count > 0
                ? $" Đã tự động hủy {cancelledOrders.Count} đơn (và hoàn kho): {string.Join(", ", cancelledOrders.Select(o => $"#{o.MaHD} ({o.TenBan})"))}"
                : " Không có đơn đang chờ nào bị ảnh hưởng.";

            var evt = new ItemOutOfStockEvent
            {
                MaMon = mon.MaMon,
                TenMon = mon.TenMon,
                MaBan = cancelledOrders.Count > 0 ? first.MaBan : null,
                TenBan = cancelledOrders.Count > 0 ? first.TenBan : null,
                AffectedOrderIds = cancelledOrders.Select(o => o.MaHD).ToList(),
                AutoCancelledOrderIds = cancelledOrders.Select(o => o.MaHD).ToList(),
                Message = $"Pha chế báo hết món '{mon.TenMon}'{reason}.{affectedText}",
                ThoiGianBao = DateTime.Now
            };

            await _hub.Clients.All.SendAsync(SignalREvents.RefreshMenu);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.NotifyItemOutOfStock, evt);
            await _notifications.SaveAsync("QuanLy", "Quầy bar báo hết món", evt.Message, "Urgent", "orders");

            foreach (var tb in autoReleasedTables)
            {
                _tableSessions.RemoveTable(tb.MaBan);
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                {
                    MaBan = tb.MaBan,
                    TenBan = tb.TenBan,
                    TrangThai = tb.TrangThai
                });
            }

            foreach (var co in cancelledOrders)
            {
                var statusEvt = new OrderStatusChangedEvent
                {
                    MaHD = co.MaHD,
                    MaBan = co.MaBan,
                    MaKH = co.MaKH,
                    LoaiDon = co.LoaiDon,
                    TrangThaiDon = OrderStatus.DaHuy,
                    DaPhaCheXong = true,
                    Message = $"Pha chế báo hết món '{mon.TenMon}' — Đơn #{co.MaHD} đã được tự động hủy!"
                };
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                await SendToOrderCustomerAsync(co.MaBan, co.MaKH, SignalREvents.UpdateOrderStatus, statusEvt);
            }

            foreach (var grp in cancelledOrders.Where(o => o.MaBan.HasValue).GroupBy(o => (MaBan: o.MaBan!.Value, o.TenBan)))
            {
                var tableOrderIds = grp.Select(o => o.MaHD).ToList();
                var tableEvt = new ItemOutOfStockEvent
                {
                    MaMon = mon.MaMon,
                    TenMon = mon.TenMon,
                    MaBan = grp.Key.MaBan,
                    TenBan = grp.Key.TenBan,
                    AffectedOrderIds = tableOrderIds,
                    AutoCancelledOrderIds = tableOrderIds,
                    Message = $"Pha chế báo hết món '{mon.TenMon}'{reason}. Đã tự động hủy {tableOrderIds.Count} đơn của {grp.Key.TenBan}: {string.Join(", ", tableOrderIds.Select(id => $"#{id}"))}.",
                    ThoiGianBao = evt.ThoiGianBao
                };
                await _hub.Clients.Group(SignalREvents.TableGroup(grp.Key.MaBan)).SendAsync(SignalREvents.NotifyItemOutOfStock, tableEvt);
            }

            foreach (var grp in cancelledOrders.Where(o => !o.MaBan.HasValue && o.MaKH.HasValue).GroupBy(o => o.MaKH!.Value))
            {
                var custOrderIds = grp.Select(o => o.MaHD).ToList();
                var custEvt = new ItemOutOfStockEvent
                {
                    MaMon = mon.MaMon,
                    TenMon = mon.TenMon,
                    MaBan = null,
                    MaKH = grp.Key,
                    TenBan = "Mang về",
                    AffectedOrderIds = custOrderIds,
                    AutoCancelledOrderIds = custOrderIds,
                    Message = $"Pha chế báo hết món '{mon.TenMon}'{reason}. Đã tự động hủy {custOrderIds.Count} đơn Mang về: {string.Join(", ", custOrderIds.Select(id => $"#{id}"))}.",
                    ThoiGianBao = evt.ThoiGianBao
                };
                await _hub.Clients.Group(SignalREvents.CustomerGroup(grp.Key)).SendAsync(SignalREvents.NotifyItemOutOfStock, custEvt);
                await _notifications.SaveAsync("Customer", "Thông báo hết món", custEvt.Message, "Warning", "track", grp.Key);
            }

            Console.WriteLine($"[KDS] Bao het mon #{mon.MaMon} ({mon.TenMon}) -> Tu dong huy {cancelledOrders.Count} don.");
            return Ok(ApiResponse<ItemOutOfStockEvent>.Ok(evt, evt.Message));
        }

        private static KdsOrderCardDto MapKdsCard(HoaDon h, int earlierQueueCount)
        {
            var (etaMinutes, readyAt) = PrepTimeEstimator.ResolveForOrder(h, earlierQueueCount);
            string loaiDon = string.IsNullOrWhiteSpace(h.LoaiDon)
                ? (h.MaBan.HasValue ? OrderTypes.TaiQuan : OrderTypes.MangVe)
                : h.LoaiDon;
            string tenBan = loaiDon == OrderTypes.MangVe || !h.MaBan.HasValue
                ? "Mang về"
                : (h.Ban?.TenBan ?? $"Bàn {h.MaBan}");

            return new KdsOrderCardDto
            {
                MaHD = h.MaHD,
                NgayLap = h.NgayLap,
                MaBan = h.MaBan,
                TenBan = tenBan,
                LoaiDon = loaiDon,
                TenKH = h.KhachHang?.TenKH ?? "Khách lẻ",
                TrangThaiDon = h.TrangThaiDon,
                ThoiGianDuKienPhut = etaMinutes,
                ThoiGianDuKienXong = readyAt,
                DaThanhToan = h.TrangThaiDon == OrderStatus.DaThanhToan,
                DaPhaCheXong = h.DaPhaCheXong,
                Items = h.ChiTietHoaDons.Select(c => new OrderItemDto
                {
                    MaCTHD = c.MaCTHD,
                    MaMon = c.MaMon,
                    TenMon = c.MonAn?.TenMon ?? $"Món #{c.MaMon}",
                    SoLuong = c.SoLuong,
                    DonGia = c.DonGia,
                    GiaTopping = c.GiaTopping,
                    GhiChu = c.GhiChu
                }).ToList()
            };
        }
    }
}
