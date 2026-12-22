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

        // UC11 nâng cấp: Barista báo hết món -> Đánh dấu Hết hàng + chỉ bỏ món hết khỏi đơn có nhiều món (chỉ hủy hẳn nếu đơn chỉ còn món đó)
        // + Hoàn kho chính xác cho phần bị hủy/bỏ + Cảnh báo khẩn các đơn ĐÃ THANH TOÁN nhưng chưa pha xong!
        [HttpPost("out-of-stock/{maMon}")]
        public async Task<IActionResult> ReportOutOfStock(int maMon, [FromBody] ReportOutOfStockRequest? req = null)
        {
            MonAn? mon = null;
            var cancelledOrders = new List<(int MaHD, int? MaBan, int? MaKH, string LoaiDon, string TenBan)>();
            var adjustedOrders = new List<(int MaHD, int? MaBan, int? MaKH, string LoaiDon, string TenBan, string TrangThaiDon, int RemovedQty, decimal NewTotal)>();
            var paidAffectedOrders = new List<(int MaHD, int? MaBan, int? MaKH, string LoaiDon, string TenBan, int AffectedQty)>();
            var autoReleasedTables = new List<Ban>();

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                var notFound = await strategy.ExecuteAsync<bool>(async () =>
                {
                    _db.ChangeTracker.Clear();
                    cancelledOrders.Clear();
                    adjustedOrders.Clear();
                    paidAffectedOrders.Clear();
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
                            .Where(h => (h.TrangThaiDon == OrderStatus.ChoXacNhan
                                         || h.TrangThaiDon == OrderStatus.DangPhaChe
                                         || (h.TrangThaiDon == OrderStatus.DaThanhToan && !h.DaPhaCheXong))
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
                                    .ThenInclude(c => c.MonAn)
                                        .ThenInclude(m => m!.DanhMuc)
                                .FirstOrDefaultAsync(h => h.MaHD == id);
                            if (loaded != null && (loaded.TrangThaiDon == OrderStatus.ChoXacNhan
                                                   || loaded.TrangThaiDon == OrderStatus.DangPhaChe
                                                   || (loaded.TrangThaiDon == OrderStatus.DaThanhToan && !loaded.DaPhaCheXong)))
                            {
                                affected.Add(loaded);
                            }
                        }

                        var affectedTableIds = new HashSet<int>();
                        foreach (var hd in affected)
                        {
                            string label = hd.LoaiDon == OrderTypes.MangVe || !hd.MaBan.HasValue
                                ? "Mang về"
                                : (hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}");

                            var outLines = hd.ChiTietHoaDons.Where(c => c.MaMon == maMon).ToList();
                            if (outLines.Count == 0) continue;

                            // Trường hợp 1: Đơn đã thanh toán trước nhưng chưa pha xong -> không tự ý hủy/sửa hóa đơn đã thu tiền, báo khẩn Thu ngân xử lý đổi món/hoàn tiền!
                            if (hd.TrangThaiDon == OrderStatus.DaThanhToan && !hd.DaPhaCheXong)
                            {
                                int qty = outLines.Sum(c => c.SoLuong);
                                paidAffectedOrders.Add((hd.MaHD, hd.MaBan, hd.MaKH, hd.LoaiDon, label, qty));
                                continue;
                            }

                            var remainingLines = hd.ChiTietHoaDons.Where(c => c.MaMon != maMon).ToList();
                            if (remainingLines.Count == 0)
                            {
                                // Đơn chỉ chứa duy nhất món hết hàng -> hủy đơn & hoàn kho (nếu đã duyệt DangPhaChe)
                                if (hd.TrangThaiDon == OrderStatus.DangPhaChe)
                                    await OrderIngredientHelper.RefundIngredientsAsync(_db, outLines);

                                hd.TrangThaiDon = OrderStatus.DaHuy;
                                hd.DaPhaCheXong = true;
                                if (hd.MaBan.HasValue)
                                    affectedTableIds.Add(hd.MaBan.Value);
                                cancelledOrders.Add((hd.MaHD, hd.MaBan, hd.MaKH, hd.LoaiDon, label));
                            }
                            else
                            {
                                // Đơn còn các món khác -> chỉ gỡ bỏ dòng món hết hàng, hoàn kho phần bị gỡ (nếu DangPhaChe), giữ nguyên các món còn hàng!
                                if (hd.TrangThaiDon == OrderStatus.DangPhaChe)
                                    await OrderIngredientHelper.RefundIngredientsAsync(_db, outLines);

                                int removedQty = outLines.Sum(c => c.SoLuong);
                                foreach (var line in outLines)
                                {
                                    hd.ChiTietHoaDons.Remove(line);
                                    _db.ChiTietHoaDons.Remove(line);
                                }

                                decimal newTotal = remainingLines.Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
                                hd.TongTien = newTotal;
                                adjustedOrders.Add((hd.MaHD, hd.MaBan, hd.MaKH, hd.LoaiDon, label, hd.TrangThaiDon, removedQty, newTotal));
                            }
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
                return StatusCode(500, ApiResponse<ItemOutOfStockEvent>.Fail($"Lỗi báo hết món: {ex.Message}"));
            }

            var allAffectedIds = cancelledOrders.Select(o => o.MaHD)
                .Concat(adjustedOrders.Select(o => o.MaHD))
                .Concat(paidAffectedOrders.Select(o => o.MaHD))
                .Distinct()
                .ToList();

            string reason = string.IsNullOrWhiteSpace(req?.LyDo) ? "" : $" ({req.LyDo.Trim()})";
            var summaryParts = new List<string>();
            if (cancelledOrders.Count > 0)
                summaryParts.Add($"Đã tự động hủy {cancelledOrders.Count} đơn chỉ gồm món này (và hoàn kho): {string.Join(", ", cancelledOrders.Select(o => $"#{o.MaHD} ({o.TenBan})"))}");
            if (adjustedOrders.Count > 0)
                summaryParts.Add($"Đã bỏ món hết khỏi {adjustedOrders.Count} đơn nhiều món (các món còn lại vẫn tiếp tục phục vụ): {string.Join(", ", adjustedOrders.Select(o => $"#{o.MaHD} ({o.TenBan})"))}");
            if (paidAffectedOrders.Count > 0)
                summaryParts.Add($"CẢNH BÁO {paidAffectedOrders.Count} đơn ĐÃ THANH TOÁN chờ pha chế chứa món này — Thu ngân cần đổi món/hoàn tiền: {string.Join(", ", paidAffectedOrders.Select(o => $"#{o.MaHD} ({o.TenBan})"))}");

            string affectedText = summaryParts.Count > 0
                ? " " + string.Join(". ", summaryParts) + "."
                : " Không có đơn đang chờ nào bị ảnh hưởng.";

            int? firstMaBan = cancelledOrders.Select(o => o.MaBan)
                .Concat(adjustedOrders.Select(o => o.MaBan))
                .Concat(paidAffectedOrders.Select(o => o.MaBan))
                .FirstOrDefault(b => b.HasValue);
            string? firstTenBan = cancelledOrders.Select(o => o.TenBan)
                .Concat(adjustedOrders.Select(o => o.TenBan))
                .Concat(paidAffectedOrders.Select(o => o.TenBan))
                .FirstOrDefault();

            var evt = new ItemOutOfStockEvent
            {
                MaMon = mon.MaMon,
                TenMon = mon.TenMon,
                MaBan = firstMaBan,
                TenBan = firstTenBan,
                AffectedOrderIds = allAffectedIds,
                AutoCancelledOrderIds = cancelledOrders.Select(o => o.MaHD).ToList(),
                AdjustedOrderIds = adjustedOrders.Select(o => o.MaHD).ToList(),
                PaidAffectedOrderIds = paidAffectedOrders.Select(o => o.MaHD).ToList(),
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

            foreach (var adj in adjustedOrders)
            {
                var statusEvt = new OrderStatusChangedEvent
                {
                    MaHD = adj.MaHD,
                    MaBan = adj.MaBan,
                    MaKH = adj.MaKH,
                    LoaiDon = adj.LoaiDon,
                    TrangThaiDon = adj.TrangThaiDon,
                    DaPhaCheXong = false,
                    RequiresRefresh = true,
                    Message = $"Pha chế báo hết món '{mon.TenMon}' — Đã bỏ {adj.RemovedQty}x món hết khỏi đơn #{adj.MaHD} (các món còn lại vẫn đang xử lý, tổng mới: {adj.NewTotal:N0} đ)."
                };
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                await SendToOrderCustomerAsync(adj.MaBan, adj.MaKH, SignalREvents.UpdateOrderStatus, statusEvt);
            }

            // Gom thông báo theo bàn cho toàn bộ đơn bị ảnh hưởng (hủy, gỡ bớt món, hoặc đã thanh toán cần đổi món)
            var allTableTargets = cancelledOrders.Where(o => o.MaBan.HasValue).Select(o => (MaBan: o.MaBan!.Value, o.TenBan, o.MaHD, Kind: "cancel"))
                .Concat(adjustedOrders.Where(o => o.MaBan.HasValue).Select(o => (MaBan: o.MaBan!.Value, o.TenBan, o.MaHD, Kind: "adjust")))
                .Concat(paidAffectedOrders.Where(o => o.MaBan.HasValue).Select(o => (MaBan: o.MaBan!.Value, o.TenBan, o.MaHD, Kind: "paid")));

            foreach (var grp in allTableTargets.GroupBy(o => (o.MaBan, o.TenBan)))
            {
                var cancelIds = grp.Where(x => x.Kind == "cancel").Select(x => x.MaHD).Distinct().ToList();
                var adjustIds = grp.Where(x => x.Kind == "adjust").Select(x => x.MaHD).Distinct().ToList();
                var paidIds = grp.Where(x => x.Kind == "paid").Select(x => x.MaHD).Distinct().ToList();
                var msgParts = new List<string>();
                if (cancelIds.Count > 0) msgParts.Add($"đã hủy đơn {string.Join(", ", cancelIds.Select(id => $"#{id}"))}");
                if (adjustIds.Count > 0) msgParts.Add($"đã gỡ món hết khỏi đơn {string.Join(", ", adjustIds.Select(id => $"#{id}"))} (các món còn lại vẫn được phục vụ)");
                if (paidIds.Count > 0) msgParts.Add($"đơn đã thanh toán {string.Join(", ", paidIds.Select(id => $"#{id}"))} có chứa món hết — nhân viên sẽ hỗ trợ đổi món hoặc hoàn tiền");

                var tableEvt = new ItemOutOfStockEvent
                {
                    MaMon = mon.MaMon,
                    TenMon = mon.TenMon,
                    MaBan = grp.Key.MaBan,
                    TenBan = grp.Key.TenBan,
                    AffectedOrderIds = grp.Select(x => x.MaHD).Distinct().ToList(),
                    AutoCancelledOrderIds = cancelIds,
                    AdjustedOrderIds = adjustIds,
                    PaidAffectedOrderIds = paidIds,
                    Message = $"Pha chế báo hết món '{mon.TenMon}'{reason}: {string.Join("; ", msgParts)}.",
                    ThoiGianBao = evt.ThoiGianBao
                };
                await _hub.Clients.Group(SignalREvents.TableGroup(grp.Key.MaBan)).SendAsync(SignalREvents.NotifyItemOutOfStock, tableEvt);
            }

            // Gom thông báo cho các đơn Mang về theo MaKH
            var allTakeawayTargets = cancelledOrders.Where(o => !o.MaBan.HasValue && o.MaKH.HasValue).Select(o => (MaKH: o.MaKH!.Value, o.MaHD, Kind: "cancel"))
                .Concat(adjustedOrders.Where(o => !o.MaBan.HasValue && o.MaKH.HasValue).Select(o => (MaKH: o.MaKH!.Value, o.MaHD, Kind: "adjust")))
                .Concat(paidAffectedOrders.Where(o => !o.MaBan.HasValue && o.MaKH.HasValue).Select(o => (MaKH: o.MaKH!.Value, o.MaHD, Kind: "paid")));

            foreach (var grp in allTakeawayTargets.GroupBy(o => o.MaKH))
            {
                var cancelIds = grp.Where(x => x.Kind == "cancel").Select(x => x.MaHD).Distinct().ToList();
                var adjustIds = grp.Where(x => x.Kind == "adjust").Select(x => x.MaHD).Distinct().ToList();
                var paidIds = grp.Where(x => x.Kind == "paid").Select(x => x.MaHD).Distinct().ToList();
                var msgParts = new List<string>();
                if (cancelIds.Count > 0) msgParts.Add($"đã hủy đơn Mang về {string.Join(", ", cancelIds.Select(id => $"#{id}"))}");
                if (adjustIds.Count > 0) msgParts.Add($"đã gỡ món hết khỏi đơn Mang về {string.Join(", ", adjustIds.Select(id => $"#{id}"))} (các món còn lại vẫn tiếp tục pha)");
                if (paidIds.Count > 0) msgParts.Add($"đơn Mang về đã thanh toán {string.Join(", ", paidIds.Select(id => $"#{id}"))} có chứa món hết — vui lòng liên hệ quầy để đổi món/hoàn tiền");

                var custEvt = new ItemOutOfStockEvent
                {
                    MaMon = mon.MaMon,
                    TenMon = mon.TenMon,
                    MaBan = null,
                    MaKH = grp.Key,
                    TenBan = "Mang về",
                    AffectedOrderIds = grp.Select(x => x.MaHD).Distinct().ToList(),
                    AutoCancelledOrderIds = cancelIds,
                    AdjustedOrderIds = adjustIds,
                    PaidAffectedOrderIds = paidIds,
                    Message = $"Pha chế báo hết món '{mon.TenMon}'{reason}: {string.Join("; ", msgParts)}.",
                    ThoiGianBao = evt.ThoiGianBao
                };
                await _hub.Clients.Group(SignalREvents.CustomerGroup(grp.Key)).SendAsync(SignalREvents.NotifyItemOutOfStock, custEvt);
                await _notifications.SaveAsync("Customer", "Thông báo hết món", custEvt.Message, "Warning", "track", grp.Key);
            }

            Console.WriteLine($"[KDS] Bao het mon #{mon.MaMon} ({mon.TenMon}) -> Huy={cancelledOrders.Count}, BoMon={adjustedOrders.Count}, DaTT={paidAffectedOrders.Count}.");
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
