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
    public class OrdersController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly TableSessionRegistry _tableSessions;
        private readonly NotificationStoreService _notifications;

        public OrdersController(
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

        private Task SendToOrderCustomerAsync(HoaDon hd, string method, object payload)
        {
            if (hd.MaBan.HasValue)
                return _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan.Value)).SendAsync(method, payload);
            if (hd.MaKH.HasValue && hd.MaKH.Value > 0)
                return _hub.Clients.Group(SignalREvents.CustomerGroup(hd.MaKH.Value)).SendAsync(method, payload);
            return Task.CompletedTask;
        }

        private Task SaveOrderCustomerNotifAsync(HoaDon hd, string title, string message, string kind = "Info", string? targetTab = "track")
        {
            if (hd.MaKH.HasValue && hd.MaKH.Value > 0)
                return _notifications.SaveAsync("Customer", title, message, kind, targetTab, hd.MaKH.Value);
            return Task.CompletedTask;
        }

        // UC07: Đặt món tại bàn (kiểm tra tồn kho tạm tính -> lưu Chờ xác nhận -> bắn SignalR sang Quầy)
        [HttpPost("place")]
        public async Task<IActionResult> PlaceOrder([FromBody] PlaceOrderRequest req)
        {
            if (req.Items == null || req.Items.Count == 0)
                return BadRequest(ApiResponse<OrderDto>.Fail("Giỏ hàng đang trống."));

            bool isStaff = CallerClaimsHelper.IsStaff(User);
            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (!isStaff)
            {
                if (callerId == null || callerId <= 0)
                    return Unauthorized(ApiResponse<OrderDto>.Fail("Phiên đăng nhập không hợp lệ."));
                if (req.MaKH.HasValue && req.MaKH.Value > 0 && req.MaKH.Value != callerId.Value)
                    return StatusCode(403, ApiResponse<OrderDto>.Fail("Bạn không thể đặt món thay cho tài khoản khách hàng khác."));
            }

            int? effectiveMaKH = !isStaff ? callerId : req.MaKH;
            bool isTakeaway = string.Equals(req.LoaiDon, OrderTypes.MangVe, StringComparison.OrdinalIgnoreCase) || !req.MaBan.HasValue;
            if (!isTakeaway && (!req.MaBan.HasValue || req.MaBan.Value <= 0))
                return BadRequest(ApiResponse<OrderDto>.Fail("Vui lòng chọn bàn hợp lệ hoặc chọn Mua mang về."));
            if (isTakeaway && !isStaff && (!effectiveMaKH.HasValue || effectiveMaKH.Value <= 0))
                return Unauthorized(ApiResponse<OrderDto>.Fail("Phiên đăng nhập không hợp lệ."));

            foreach (var item in req.Items)
            {
                if (item.SoLuong <= 0)
                    return BadRequest(ApiResponse<OrderDto>.Fail("Số lượng món phải lớn hơn 0."));
                if (!string.IsNullOrWhiteSpace(item.GhiChuThem) && item.GhiChuThem.Trim().Length > 150)
                    return BadRequest(ApiResponse<OrderDto>.Fail("Ghi chú thêm cho mỗi món tối đa 150 ký tự."));
            }

            HoaDon? hoaDon = null;
            Ban? lockedTable = null;
            bool tableStatusChanged = false;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    hoaDon = null;
                    lockedTable = null;
                    tableStatusChanged = false;
                    earlyFail = null;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        Ban? table = null;
                        if (!isTakeaway)
                        {
                            table = await _db.Bans
                                .FromSqlInterpolated($"SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {req.MaBan!.Value}")
                                .FirstOrDefaultAsync();
                            if (table == null)
                            {
                                await tx.RollbackAsync();
                                earlyFail = NotFound(ApiResponse<OrderDto>.Fail("Không tìm thấy bàn."));
                                return;
                            }

                            // Chặn Client bị Quản lý giải phóng (kick) hoặc bàn đang phục vụ khách khác cố tình đặt món
                            if (table.TrangThai == TableStatus.Trong)
                            {
                                await tx.RollbackAsync();
                                earlyFail = Conflict(ApiResponse<OrderDto>.Fail($"{table.TenBan} đã được giải phóng. Vui lòng chọn lại bàn trước khi đặt món!"));
                                return;
                            }

                            if (!isStaff)
                            {
                                if (await _tableSessions.HasDifferentOwnerAsync(_db, req.MaBan.Value, callerId!.Value))
                                {
                                    await tx.RollbackAsync();
                                    earlyFail = Conflict(ApiResponse<OrderDto>.Fail($"{table.TenBan} hiện đang phục vụ khách hàng khác. Vui lòng chọn bàn khác!"));
                                    return;
                                }

                                if (!await _tableSessions.IsTableOwnedByCustomerAsync(_db, req.MaBan.Value, callerId.Value))
                                {
                                    await tx.RollbackAsync();
                                    earlyFail = StatusCode(403, ApiResponse<OrderDto>.Fail($"Bạn chưa giữ phiên hợp lệ tại {table.TenBan}. Vui lòng chọn lại bàn!"));
                                    return;
                                }
                            }
                            else if (req.MaKH.HasValue && req.MaKH.Value > 0)
                            {
                                if (await _tableSessions.HasDifferentOwnerAsync(_db, req.MaBan.Value, req.MaKH.Value))
                                {
                                    await tx.RollbackAsync();
                                    earlyFail = Conflict(ApiResponse<OrderDto>.Fail($"{table.TenBan} hiện đang phục vụ khách hàng khác. Vui lòng chọn bàn khác!"));
                                    return;
                                }
                            }
                        }

                        var monIds = req.Items.Select(i => i.MaMon).Distinct().ToList();
                        var monMap = await _db.MonAns.Include(m => m.DanhMuc).Where(m => monIds.Contains(m.MaMon)).ToDictionaryAsync(m => m.MaMon);

                        var allToppingIds = req.Items.SelectMany(i => i.ToppingIds).Distinct().ToList();
                        var toppingMap = await _db.Toppings.Where(t => allToppingIds.Contains(t.MaTopping)).ToDictionaryAsync(t => t.MaTopping);

                        // 1. Tính tổng nguyên liệu cần dùng tạm tính (Món + hệ số Size L + Topping) để kiểm tra tồn kho
                        var neededIngredients = new Dictionary<int, decimal>();

                        var recipes = await _db.CongThucDinhLuongs
                            .Include(r => r.NguyenLieu)
                            .Where(r => monIds.Contains(r.MaMon))
                            .ToListAsync();

                        var toppingRecipes = await _db.NguyenLieuToppings
                            .Where(r => allToppingIds.Contains(r.MaTopping))
                            .ToListAsync();

                        foreach (var item in req.Items)
                        {
                            if (!monMap.TryGetValue(item.MaMon, out var mon))
                            {
                                await tx.RollbackAsync();
                                earlyFail = BadRequest(ApiResponse<OrderDto>.Fail($"Món mã #{item.MaMon} không tồn tại."));
                                return;
                            }
                            if (mon.TrangThai != "ConHang")
                            {
                                await tx.RollbackAsync();
                                earlyFail = BadRequest(ApiResponse<OrderDto>.Fail($"Món '{mon.TenMon}' hiện đã hết hàng hoặc ngừng phục vụ."));
                                return;
                            }

                            decimal sizeMult = OrderIngredientHelper.GetSizeMultiplier(item.Size);
                            foreach (var r in recipes.Where(x => x.MaMon == item.MaMon))
                            {
                                decimal perUnit = OrderIngredientHelper.ScaleRecipeQuantity(r.SoLuongCan, sizeMult, r.NguyenLieu?.DonViTinh);
                                neededIngredients[r.MaNL] = neededIngredients.GetValueOrDefault(r.MaNL) + (perUnit * item.SoLuong);
                            }

                            foreach (var tid in item.ToppingIds)
                            {
                                foreach (var tr in toppingRecipes.Where(x => x.MaTopping == tid))
                                {
                                    neededIngredients[tr.MaNL] = neededIngredients.GetValueOrDefault(tr.MaNL) + (tr.SoLuongCan * item.SoLuong);
                                }
                            }
                        }

                        if (neededIngredients.Count > 0)
                        {
                            var nlIds = neededIngredients.Keys.ToList();
                            var stockMap = await _db.NguyenLieus.Where(n => nlIds.Contains(n.MaNL)).ToDictionaryAsync(n => n.MaNL);

                            foreach (var (maNL, requiredQty) in neededIngredients)
                            {
                                if (stockMap.TryGetValue(maNL, out var nl) && nl.SoLuongTon < requiredQty)
                                {
                                    await tx.RollbackAsync();
                                    earlyFail = BadRequest(ApiResponse<OrderDto>.Fail(
                                        $"Nguyên liệu '{nl.TenNL}' trong kho không đủ (Còn {nl.SoLuongTon:0.##} {nl.DonViTinh}, cần {requiredQty:0.##} {nl.DonViTinh}). Vui lòng giảm số lượng hoặc chọn món khác!"));
                                    return;
                                }
                            }
                        }

                        // 2. Tạo hóa đơn và chi tiết hóa đơn ở trạng thái "Chờ xác nhận"
                        var newOrder = new HoaDon
                        {
                            NgayLap = DateTime.Now,
                            MaBan = isTakeaway ? null : req.MaBan,
                            LoaiDon = isTakeaway ? OrderTypes.MangVe : OrderTypes.TaiQuan,
                            MaKH = effectiveMaKH,
                            TrangThaiDon = OrderStatus.ChoXacNhan,
                            TienGiam = 0
                        };

                        decimal tongTien = 0;
                        foreach (var item in req.Items)
                        {
                            var mon = monMap[item.MaMon];
                            decimal sizeExtra = item.Size.Equals("L", StringComparison.OrdinalIgnoreCase) ? 5000m : 0m;
                            decimal toppingPrice = 0;
                            var toppingNames = new List<string>();

                            foreach (var tid in item.ToppingIds)
                            {
                                if (toppingMap.TryGetValue(tid, out var tp))
                                {
                                    toppingPrice += tp.DonGia;
                                    toppingNames.Add(tp.TenTopping);
                                }
                            }

                            var noteParts = new List<string>();
                            if (!string.IsNullOrWhiteSpace(item.Size))
                                noteParts.Add($"Size {item.Size.Trim()}");
                            if (!string.IsNullOrWhiteSpace(item.MucDa))
                                noteParts.Add(item.MucDa.Trim());
                            if (!string.IsNullOrWhiteSpace(item.MucDuong))
                                noteParts.Add(item.MucDuong.Trim());
                            if (toppingNames.Count > 0)
                                noteParts.Add($"Topping: {string.Join(", ", toppingNames)}");
                            var sanitizedNote = OrderIngredientHelper.SanitizeFreeTextNote(item.GhiChuThem);
                            if (!string.IsNullOrEmpty(sanitizedNote))
                                noteParts.Add($"Ghi chú: {sanitizedNote}");

                            string fullNote = string.Join(" | ", noteParts);
                            if (fullNote.Length > 490)
                                fullNote = fullNote[..490];

                            decimal donGiaMon = mon.DonGia + sizeExtra;
                            tongTien += (donGiaMon + toppingPrice) * item.SoLuong;

                            newOrder.ChiTietHoaDons.Add(new ChiTietHoaDon
                            {
                                MaMon = item.MaMon,
                                MonAn = mon,
                                SoLuong = item.SoLuong,
                                DonGia = donGiaMon,
                                GiaTopping = toppingPrice,
                                GhiChu = fullNote
                            });
                        }

                        int brewingAhead = await _db.HoaDons.CountAsync(h =>
                            h.TrangThaiDon == OrderStatus.DangPhaChe ||
                            (h.TrangThaiDon == OrderStatus.DaThanhToan && !h.DaPhaCheXong));
                        newOrder.ThoiGianDuKienPhut = PrepTimeEstimator.EstimateWithQueue(newOrder.ChiTietHoaDons, brewingAhead);
                        newOrder.TongTien = tongTien;

                        if (!isTakeaway && table != null && (table.TrangThai == TableStatus.ChoThanhToan || table.TrangThai == TableStatus.DatTruoc))
                        {
                            table.TrangThai = TableStatus.DangPhucVu;
                            tableStatusChanged = true;
                        }

                        _db.HoaDons.Add(newOrder);
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        hoaDon = newOrder;
                        lockedTable = table;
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
                return StatusCode(500, ApiResponse<OrderDto>.Fail($"Lỗi đặt món: {ex.Message}"));
            }

            if (earlyFail != null)
                return earlyFail;

            if (hoaDon == null || (!isTakeaway && lockedTable == null))
                return StatusCode(500, ApiResponse<OrderDto>.Fail("Không thể tạo đơn hàng."));

            if (!isTakeaway && req.MaBan.HasValue && effectiveMaKH.HasValue && effectiveMaKH.Value > 0)
                _tableSessions.SetOwner(req.MaBan.Value, effectiveMaKH.Value, preserveExistingStart: true);

            var dto = await OrderIngredientHelper.BuildOrderDtoAsync(_db, hoaDon.MaHD);

            // 3. Đồng bộ trạng thái bàn nếu có chuyển đổi
            if (tableStatusChanged && lockedTable != null)
            {
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                {
                    MaBan = lockedTable.MaBan,
                    TenBan = lockedTable.TenBan,
                    TrangThai = lockedTable.TrangThai
                });
            }

            // 4. Đẩy đơn hàng mới qua SignalR xuống cả Client 2 (Quản lý/Thu ngân) và Client 3 (KDS Pha chế)
            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.ReceiveNewOrder, dto);
            await _hub.Clients.Group(SignalREvents.GroupKDS)
                .SendAsync(SignalREvents.ReceiveNewOrder, dto);

            string placeLabel = dto!.LoaiDon == OrderTypes.MangVe ? "Mang về" : dto.TenBan;
            string itemSummary = $"{dto.Items.Sum(i => i.SoLuong)} món • {dto.TongTien:N0} đ — Chờ xác nhận.";
            await _notifications.SaveAsync("QuanLy", $"Đơn mới #{dto.MaHD} ({placeLabel})", itemSummary, "Warning", "orders");
            await _notifications.SaveAsync("KDS", $"Đơn mới chờ duyệt #{dto.MaHD}", $"{placeLabel} • {dto.Items.Sum(i => i.SoLuong)} món chờ xác nhận.", "Warning", "pending");

            Console.WriteLine($"[ORDER] {placeLabel} vua dat don #{hoaDon.MaHD} - Tong: {hoaDon.TongTien:N0}d - ETA: {hoaDon.ThoiGianDuKienPhut}p");

            return Ok(ApiResponse<OrderDto>.Ok(dto, $"Đặt món thành công! Mã đơn #{hoaDon.MaHD} ({placeLabel}) đã gửi xuống quầy (dự kiến ~{hoaDon.ThoiGianDuKienPhut} phút)."));
        }

        // Lấy danh sách đơn Mua mang về (Takeaway) của khách hàng đang đăng nhập
        [HttpGet("my-takeaway")]
        public async Task<IActionResult> GetMyTakeawayOrders()
        {
            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (callerId == null || callerId <= 0)
                return Unauthorized(ApiResponse<List<OrderDto>>.Fail("Phiên đăng nhập không hợp lệ."));

            var recentCancelledCutoff = DateTime.Now.AddMinutes(-90);
            var recentDonePaidCutoff = DateTime.Now.AddMinutes(-30);
            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                .Where(h => h.MaKH == callerId.Value
                            && (h.LoaiDon == OrderTypes.MangVe || h.MaBan == null)
                            && (
                                (h.TrangThaiDon != OrderStatus.DaThanhToan && h.TrangThaiDon != OrderStatus.DaHuy)
                                || (h.TrangThaiDon == OrderStatus.DaThanhToan && (!h.DaPhaCheXong || h.NgayLap >= recentDonePaidCutoff))
                                || (h.TrangThaiDon == OrderStatus.DaHuy && h.NgayLap >= recentCancelledCutoff)
                            ))
                .OrderByDescending(h => h.NgayLap)
                .ToListAsync();

            return Ok(ApiResponse<List<OrderDto>>.Ok(orders.Select(OrderIngredientHelper.MapOrderDto).ToList()));
        }

        // Lấy danh sách đơn hàng của bàn hiện tại để khách theo dõi trạng thái
        [HttpGet("by-table/{maBan}")]
        public async Task<IActionResult> GetOrdersByTable(int maBan)
        {
            bool isStaff = CallerClaimsHelper.IsStaff(User);
            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (!isStaff)
            {
                if (callerId == null || callerId <= 0)
                    return Unauthorized(ApiResponse<List<OrderDto>>.Fail("Phiên đăng nhập không hợp lệ."));
                if (!await _tableSessions.IsTableOwnedByCustomerAsync(_db, maBan, callerId.Value))
                    return StatusCode(403, ApiResponse<List<OrderDto>>.Fail("Bạn không có quyền xem đơn hàng của bàn này."));
            }

            var sessionStartLocal = _tableSessions.GetSessionStart(maBan)?.ToLocalTime().AddSeconds(-2);
            var recentCutoff = sessionStartLocal ?? DateTime.Now.AddMinutes(-90);
            int? scopeCustomerId = !isStaff ? callerId : null;

            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                .Where(h => h.MaBan == maBan
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && (h.TrangThaiDon != OrderStatus.DaHuy
                                || (h.NgayLap >= recentCutoff && (scopeCustomerId == null || h.MaKH == null || h.MaKH == scopeCustomerId))))
                .OrderByDescending(h => h.NgayLap)
                .ToListAsync();

            var result = orders.Select(OrderIngredientHelper.MapOrderDto).ToList();
            return Ok(ApiResponse<List<OrderDto>>.Ok(result));
        }

        // UC09: Lấy danh sách đơn đang hoạt động cho màn hình Quản lý / Thu ngân (Client 2) và Barista KDS (Client 3)
        [HttpGet("active")]
        [Authorize(Roles = "1,2,3")]
        public async Task<IActionResult> GetActiveOrders([FromQuery] string? status = null)
        {
            var query = _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                .Where(h => h.TrangThaiDon != OrderStatus.DaThanhToan && h.TrangThaiDon != OrderStatus.DaHuy);

            if (!string.IsNullOrWhiteSpace(status))
                query = query.Where(h => h.TrangThaiDon == status.Trim());

            var orders = await query
                .OrderBy(h => h.TrangThaiDon == OrderStatus.ChoXacNhan ? 0 : h.TrangThaiDon == OrderStatus.DangPhaChe ? 1 : 2)
                .ThenBy(h => h.NgayLap)
                .ToListAsync();

            return Ok(ApiResponse<List<OrderDto>>.Ok(orders.Select(OrderIngredientHelper.MapOrderDto).ToList()));
        }

        // UC09: Quản lý hoặc Barista duyệt đơn -> Kiểm tra định lượng -> Khóa & Trừ kho -> Chuyển DangPhaChe -> PushToKDS
        [HttpPost("approve/{maHD}")]
        [Authorize(Roles = "1,2,3")]
        public async Task<IActionResult> ApproveOrder(int maHD, [FromBody] ApproveOrderRequest? req = null)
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
                        var lockedHd = await _db.HoaDons
                            .FromSqlInterpolated($"SELECT * FROM HOADON WITH (UPDLOCK, ROWLOCK) WHERE MaHD = {maHD}")
                            .FirstOrDefaultAsync();

                        if (lockedHd == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<OrderApprovalResultDto>.Fail("Không tìm thấy đơn hàng."));
                        }

                        var hd = await _db.HoaDons
                            .Include(h => h.Ban)
                            .Include(h => h.KhachHang)
                            .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                            .FirstOrDefaultAsync(h => h.MaHD == maHD) ?? lockedHd;

                        if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<OrderApprovalResultDto>.Fail(
                                $"Đơn #{maHD} hiện đang ở trạng thái '{hd.TrangThaiDon}', không thể duyệt."));
                        }

                        // Tính tổng nguyên liệu tiêu hao (Món + Topping)
                        var neededIngredients = await OrderIngredientHelper.ComputeRequiredIngredientsAsync(_db, hd.ChiTietHoaDons);
                        var lowStockAlerts = new List<LowStockAlertDto>();

                        if (neededIngredients.Count > 0)
                        {
                            // Khóa bản ghi nguyên liệu theo thứ tự MaNL tăng dần tránh deadlock
                            var lockedStocks = new Dictionary<int, NguyenLieu>();
                            foreach (int maNL in neededIngredients.Keys.OrderBy(id => id))
                            {
                                var nl = await _db.NguyenLieus
                                    .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {maNL}")
                                    .FirstOrDefaultAsync();
                                if (nl != null)
                                    lockedStocks[maNL] = nl;
                            }

                            // Kiểm tra đủ tồn kho cho toàn bộ nguyên liệu trước khi trừ
                            var shortages = new List<string>();
                            foreach (var (maNL, requiredQty) in neededIngredients)
                            {
                                if (lockedStocks.TryGetValue(maNL, out var nl) && nl.SoLuongTon < requiredQty)
                                {
                                    shortages.Add($"'{nl.TenNL}' (còn {nl.SoLuongTon:0.##} {nl.DonViTinh}, cần {requiredQty:0.##} {nl.DonViTinh})");
                                }
                            }

                            if (shortages.Count > 0)
                            {
                                await tx.RollbackAsync();
                                return Conflict(ApiResponse<OrderApprovalResultDto>.Fail(
                                    $"Kho nguyên liệu không đủ để duyệt đơn #{maHD}: {string.Join("; ", shortages)}."));
                            }

                            // Trừ kho tự động và kiểm tra ngưỡng cảnh báo MinStock
                            foreach (var (maNL, requiredQty) in neededIngredients)
                            {
                                if (!lockedStocks.TryGetValue(maNL, out var nl)) continue;
                                nl.SoLuongTon -= requiredQty;

                                if (nl.SoLuongTon <= nl.MucToiThieu)
                                {
                                    lowStockAlerts.Add(new LowStockAlertDto
                                    {
                                        MaNL = nl.MaNL,
                                        TenNL = nl.TenNL,
                                        DonViTinh = nl.DonViTinh,
                                        SoLuongTon = nl.SoLuongTon,
                                        MucToiThieu = nl.MucToiThieu,
                                        Message = $"Cảnh báo tồn kho thấp: {nl.TenNL} chỉ còn {nl.SoLuongTon:0.##} {nl.DonViTinh} (ngưỡng tối thiểu {nl.MucToiThieu:0.##} {nl.DonViTinh})."
                                    });
                                }
                            }
                        }

                        int brewingAhead = await _db.HoaDons.CountAsync(h =>
                            h.MaHD != hd.MaHD &&
                            (h.TrangThaiDon == OrderStatus.DangPhaChe ||
                             (h.TrangThaiDon == OrderStatus.DaThanhToan && !h.DaPhaCheXong)));

                        hd.TrangThaiDon = OrderStatus.DangPhaChe;
                        hd.DaPhaCheXong = false;
                        hd.ThoiGianDuKienPhut = PrepTimeEstimator.EstimateWithQueue(hd.ChiTietHoaDons, brewingAhead);
                        int? callerStaffId = CallerClaimsHelper.GetUserId(User);
                        if (callerStaffId.HasValue)
                            hd.MaNV = callerStaffId.Value;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        var dto = OrderIngredientHelper.MapOrderDto(hd);

                        // 1. Đẩy sang màn hình KDS (Pha chế)
                        await _hub.Clients.Group(SignalREvents.GroupKDS)
                            .SendAsync(SignalREvents.PushToKDS, dto);

                        // 2. Báo tiến độ về Khách hàng & đồng bộ Quầy
                        var statusEvt = new OrderStatusChangedEvent
                        {
                            MaHD = hd.MaHD,
                            MaBan = hd.MaBan,
                            MaKH = hd.MaKH,
                            LoaiDon = dto.LoaiDon,
                            TrangThaiDon = hd.TrangThaiDon,
                            ThoiGianDuKienPhut = dto.ThoiGianDuKienPhut,
                            ThoiGianDuKienXong = dto.ThoiGianDuKienXong,
                            DaPhaCheXong = false,
                            Message = $"Đã duyệt đơn #{hd.MaHD} ({dto.TenBan}) và chuyển sang Pha chế! Dự kiến xong sau ~{dto.ThoiGianDuKienPhut} phút."
                        };
                        await SendToOrderCustomerAsync(hd, SignalREvents.UpdateOrderStatus, statusEvt);
                        await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                            .SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                        await SaveOrderCustomerNotifAsync(hd, $"Đơn #{hd.MaHD} đang pha chế", statusEvt.Message, "Info", "track");
                        await _notifications.SaveAsync("KDS", $"Đơn mới cần pha #{hd.MaHD}", $"{dto.TenBan} • {dto.Items.Sum(i => i.SoLuong)} món (dự kiến ~{dto.ThoiGianDuKienPhut} phút).", "Info", "brewing");

                        // 3. Bắn cảnh báo tồn kho thấp nếu có nguyên liệu chạm ngưỡng MinStock
                        foreach (var alert in lowStockAlerts)
                        {
                            await _notifications.SaveAsync("Admin", "Cảnh báo tồn kho thấp", alert.Message, "Urgent", "inventory");
                            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                                .SendAsync(SignalREvents.LowStockWarning, alert);
                        }

                        Console.WriteLine($"[APPROVE] Don #{hd.MaHD} ({dto.TenBan}) da duyet -> PushToKDS. LowStock={lowStockAlerts.Count}");

                        string msg = lowStockAlerts.Count > 0
                            ? $"Đã duyệt đơn #{hd.MaHD}, trừ kho & gửi sang KDS! (Có {lowStockAlerts.Count} nguyên liệu chạm ngưỡng tối thiểu)"
                            : $"Đã duyệt đơn #{hd.MaHD}, tự động trừ kho & đẩy sang màn hình Pha chế (KDS)!";

                        return Ok(ApiResponse<OrderApprovalResultDto>.Ok(new OrderApprovalResultDto
                        {
                            Order = dto,
                            LowStockWarnings = lowStockAlerts
                        }, msg));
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
                return StatusCode(500, ApiResponse<OrderApprovalResultDto>.Fail($"Lỗi duyệt đơn: {ex.Message}"));
            }
        }

        // UC09 (luồng thay thế 7.2/7.3): Quản lý hoặc Barista từ chối đơn Chờ xác nhận
        [HttpPost("reject/{maHD}")]
        [Authorize(Roles = "1,2,3")]
        public async Task<IActionResult> RejectOrder(int maHD, [FromBody] RejectOrderRequest? req = null)
        {
            HoaDon? rejectedOrder = null;
            IActionResult? earlyResult = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    rejectedOrder = null;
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
                            earlyResult = NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));
                            return;
                        }

                        var hd = await _db.HoaDons.Include(h => h.Ban).FirstOrDefaultAsync(h => h.MaHD == maHD) ?? lockedHd;
                        if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                        {
                            await tx.RollbackAsync();
                            earlyResult = BadRequest(ApiResponse<string>.Fail("Chỉ có thể từ chối đơn đang ở trạng thái Chờ xác nhận."));
                            return;
                        }

                        hd.TrangThaiDon = OrderStatus.DaHuy;
                        hd.DaPhaCheXong = true;
                        int? callerStaffId = CallerClaimsHelper.GetUserId(User);
                        if (callerStaffId.HasValue)
                            hd.MaNV = callerStaffId.Value;
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();
                        rejectedOrder = hd;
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
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi từ chối đơn: {ex.Message}"));
            }

            if (earlyResult != null) return earlyResult;
            if (rejectedOrder == null) return NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));

            if (rejectedOrder.MaBan.HasValue)
                await ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(rejectedOrder.MaBan.Value);

            string placeName = rejectedOrder.LoaiDon == OrderTypes.MangVe || !rejectedOrder.MaBan.HasValue
                ? "Mang về"
                : (rejectedOrder.Ban?.TenBan ?? $"Bàn {rejectedOrder.MaBan}");

            string reason = string.IsNullOrWhiteSpace(req?.LyDo)
                ? "Quầy đã từ chối đơn (nguyên liệu tạm hết hoặc cần đổi món)."
                : $"Từ chối đơn #{rejectedOrder.MaHD}: {req.LyDo.Trim()}";

            var evt = new OrderStatusChangedEvent
            {
                MaHD = rejectedOrder.MaHD,
                MaBan = rejectedOrder.MaBan,
                MaKH = rejectedOrder.MaKH,
                LoaiDon = rejectedOrder.LoaiDon,
                TrangThaiDon = rejectedOrder.TrangThaiDon,
                DaPhaCheXong = true,
                Message = reason
            };

            await SendToOrderCustomerAsync(rejectedOrder, SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await SaveOrderCustomerNotifAsync(rejectedOrder, $"Đơn #{rejectedOrder.MaHD} đã hủy", reason, "Warning", "track");
            await _notifications.SaveAsync("QuanLy", "Đơn hàng đã hủy", reason, "Warning", "orders");

            Console.WriteLine($"[REJECT] Don #{rejectedOrder.MaHD} bi tu choi: {reason}");
            return Ok(ApiResponse<string>.Ok("OK", $"Đã từ chối đơn #{rejectedOrder.MaHD} và gửi thông báo về {placeName}."));
        }

        // UC09 (luồng thay thế 5.1/5.2): Hủy đơn đã duyệt (DangPhaChe) -> Cộng hoàn trả nguyên liệu vào kho (Rollback)
        [HttpPost("cancel-approved/{maHD}")]
        [Authorize(Roles = "1,2,3")]
        public async Task<IActionResult> CancelApprovedOrder(int maHD, [FromBody] RejectOrderRequest? req = null)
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
                        var lockedHd = await _db.HoaDons
                            .FromSqlInterpolated($"SELECT * FROM HOADON WITH (UPDLOCK, ROWLOCK) WHERE MaHD = {maHD}")
                            .FirstOrDefaultAsync();

                        if (lockedHd == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));
                        }

                        var hd = await _db.HoaDons
                            .Include(h => h.Ban)
                            .Include(h => h.ChiTietHoaDons)
                            .FirstOrDefaultAsync(h => h.MaHD == maHD) ?? lockedHd;

                        if (hd.TrangThaiDon != OrderStatus.DangPhaChe)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<string>.Fail(
                                "Chỉ có thể hủy hoàn kho (Rollback) đối với đơn đang ở trạng thái Đang pha chế."));
                        }

                        await OrderIngredientHelper.RefundIngredientsAsync(_db, hd.ChiTietHoaDons);

                        hd.TrangThaiDon = OrderStatus.DaHuy;
                        hd.DaPhaCheXong = true;
                        int? callerStaffId = CallerClaimsHelper.GetUserId(User);
                        if (callerStaffId.HasValue)
                            hd.MaNV = callerStaffId.Value;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        if (hd.MaBan.HasValue)
                            await ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(hd.MaBan.Value);

                        string reason = string.IsNullOrWhiteSpace(req?.LyDo)
                            ? $"Đơn #{hd.MaHD} đã được Quầy hủy và hoàn trả nguyên liệu vào kho."
                            : $"Quầy đã hủy đơn #{hd.MaHD} (Lý do: {req.LyDo.Trim()}).";

                        var evt = new OrderStatusChangedEvent
                        {
                            MaHD = hd.MaHD,
                            MaBan = hd.MaBan,
                            MaKH = hd.MaKH,
                            LoaiDon = hd.LoaiDon,
                            TrangThaiDon = hd.TrangThaiDon,
                            DaPhaCheXong = true,
                            Message = reason
                        };

                        await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                        await SendToOrderCustomerAsync(hd, SignalREvents.UpdateOrderStatus, evt);
                        await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                        await SaveOrderCustomerNotifAsync(hd, $"Đơn #{hd.MaHD} đã hủy", reason, "Warning", "track");
                        await _notifications.SaveAsync("QuanLy", "Đơn hàng đã hủy", reason, "Warning", "orders");
                        await _notifications.SaveAsync("KDS", $"Đã hủy đơn #{hd.MaHD}", reason, "Warning", "brewing");

                        Console.WriteLine($"[ROLLBACK] Don #{hd.MaHD} da huy va hoan kho nguyen lieu.");
                        return Ok(ApiResponse<string>.Ok("OK", $"Đã hủy đơn #{hd.MaHD}, cộng hoàn trả nguyên liệu vào kho (Rollback) và gỡ khỏi KDS!"));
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
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi hủy đơn hoàn kho: {ex.Message}"));
            }
        }

        // UC08: Khách yêu cầu hủy đơn (chỉ cho hủy khi đang ở trạng thái Chờ xác nhận)
        [HttpPost("cancel-by-customer/{maHD}")]
        public async Task<IActionResult> CancelByCustomer(int maHD)
        {
            bool isStaff = CallerClaimsHelper.IsStaff(User);
            int? callerId = CallerClaimsHelper.GetUserId(User);
            HoaDon? cancelledOrder = null;
            IActionResult? earlyResult = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    cancelledOrder = null;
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
                            earlyResult = NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));
                            return;
                        }

                        var hd = await _db.HoaDons.Include(h => h.Ban).FirstOrDefaultAsync(h => h.MaHD == maHD) ?? lockedHd;

                        if (!isStaff)
                        {
                            bool canCancel = callerId.HasValue && (hd.MaKH.HasValue
                                ? hd.MaKH.Value == callerId.Value
                                : (hd.MaBan.HasValue && await _tableSessions.IsTableOwnedByCustomerAsync(_db, hd.MaBan.Value, callerId.Value)));
                            if (!canCancel)
                            {
                                await tx.RollbackAsync();
                                earlyResult = StatusCode(403, ApiResponse<string>.Fail("Bạn không có quyền hủy đơn hàng này."));
                                return;
                            }
                        }

                        if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                        {
                            await tx.RollbackAsync();
                            earlyResult = BadRequest(ApiResponse<string>.Fail("Đơn hàng đang được pha chế hoặc đã hoàn thành, không thể hủy!"));
                            return;
                        }

                        hd.TrangThaiDon = OrderStatus.DaHuy;
                        hd.DaPhaCheXong = true;
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();
                        cancelledOrder = hd;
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
                return StatusCode(500, ApiResponse<string>.Fail($"Lỗi hủy đơn hàng: {ex.Message}"));
            }

            if (earlyResult != null) return earlyResult;
            if (cancelledOrder == null) return NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));

            if (cancelledOrder.MaBan.HasValue)
                await ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(cancelledOrder.MaBan.Value);

            string placeLabel = cancelledOrder.LoaiDon == OrderTypes.MangVe || !cancelledOrder.MaBan.HasValue
                ? "Khách Mang về"
                : $"Khách tại {cancelledOrder.Ban?.TenBan ?? $"Bàn {cancelledOrder.MaBan}"}";

            var evt = new OrderStatusChangedEvent
            {
                MaHD = cancelledOrder.MaHD,
                MaBan = cancelledOrder.MaBan,
                MaKH = cancelledOrder.MaKH,
                LoaiDon = cancelledOrder.LoaiDon,
                TrangThaiDon = cancelledOrder.TrangThaiDon,
                DaPhaCheXong = true,
                Message = $"{placeLabel} đã hủy đơn #{cancelledOrder.MaHD}"
            };

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await SendToOrderCustomerAsync(cancelledOrder, SignalREvents.UpdateOrderStatus, evt);
            await _notifications.SaveAsync("QuanLy", "Đơn hàng đã hủy", evt.Message, "Warning", "orders");
            await _notifications.SaveAsync("KDS", $"Đã hủy đơn #{cancelledOrder.MaHD}", evt.Message, "Warning", "pending");

            return Ok(ApiResponse<string>.Ok("OK", $"Đã hủy đơn hàng #{cancelledOrder.MaHD} thành công."));
        }

        private async Task ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(int maBan)
        {
            bool hasOtherActive = await _db.HoaDons.AnyAsync(h =>
                h.MaBan == maBan &&
                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                h.TrangThaiDon != OrderStatus.DaHuy);

            if (hasOtherActive) return;
            if (CafeHub.HasActiveConnectionOnTable(maBan)) return;

            var table = await _db.Bans.FindAsync(maBan);
            if (table != null && table.TrangThai != TableStatus.Trong)
            {
                table.TrangThai = TableStatus.Trong;
                await _db.SaveChangesAsync();
                _tableSessions.RemoveTable(maBan);
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                {
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    TrangThai = table.TrangThai
                });
                Console.WriteLine($"[ORDER] Tu dong giai phong {table.TenBan} do da huy het don va khong con khach ket noi.");
            }
        }
    }
}
