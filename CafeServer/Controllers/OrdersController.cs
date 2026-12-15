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

        public OrdersController(CafeDbContext db, IHubContext<CafeHub> hub)
        {
            _db = db;
            _hub = hub;
        }

        // UC07: Đặt món tại bàn (kiểm tra tồn kho tạm tính -> lưu Chờ xác nhận -> bắn SignalR sang Quầy)
        [HttpPost("place")]
        public async Task<IActionResult> PlaceOrder([FromBody] PlaceOrderRequest req)
        {
            if (req.Items == null || req.Items.Count == 0)
                return BadRequest(ApiResponse<OrderDto>.Fail("Giỏ hàng đang trống."));

            var table = await _db.Bans.FindAsync(req.MaBan);
            if (table == null)
                return NotFound(ApiResponse<OrderDto>.Fail("Không tìm thấy bàn."));

            // Chặn Client bị Quản lý giải phóng (kick) hoặc bàn đang phục vụ khách khác cố tình đặt món
            if (table.TrangThai == TableStatus.Trong)
                return Conflict(ApiResponse<OrderDto>.Fail($"{table.TenBan} đã được giải phóng. Vui lòng chọn lại bàn trước khi đặt món!"));

            if (req.MaKH.HasValue && req.MaKH.Value > 0)
            {
                bool occupiedByAnotherCustomer = await _db.HoaDons.AnyAsync(h =>
                    h.MaBan == req.MaBan &&
                    h.MaKH != null &&
                    h.MaKH != req.MaKH &&
                    h.TrangThaiDon != OrderStatus.DaThanhToan &&
                    h.TrangThaiDon != OrderStatus.DaHuy);

                if (occupiedByAnotherCustomer)
                    return Conflict(ApiResponse<OrderDto>.Fail($"{table.TenBan} hiện đang phục vụ khách hàng khác. Vui lòng chọn bàn khác!"));
            }

            var monIds = req.Items.Select(i => i.MaMon).Distinct().ToList();
            var monMap = await _db.MonAns.Include(m => m.DanhMuc).Where(m => monIds.Contains(m.MaMon)).ToDictionaryAsync(m => m.MaMon);

            var allToppingIds = req.Items.SelectMany(i => i.ToppingIds).Distinct().ToList();
            var toppingMap = await _db.Toppings.Where(t => allToppingIds.Contains(t.MaTopping)).ToDictionaryAsync(t => t.MaTopping);

            // 1. Tính tổng nguyên liệu cần dùng tạm tính (Món + Topping) để kiểm tra tồn kho
            var neededIngredients = new Dictionary<int, decimal>();

            var recipes = await _db.CongThucDinhLuongs
                .Where(r => monIds.Contains(r.MaMon))
                .ToListAsync();

            var toppingRecipes = await _db.NguyenLieuToppings
                .Where(r => allToppingIds.Contains(r.MaTopping))
                .ToListAsync();

            foreach (var item in req.Items)
            {
                if (!monMap.TryGetValue(item.MaMon, out var mon) || mon.TrangThai != "ConHang")
                    return BadRequest(ApiResponse<OrderDto>.Fail($"Món mã #{item.MaMon} hiện đã hết hàng hoặc ngừng phục vụ."));

                if (item.SoLuong <= 0)
                    return BadRequest(ApiResponse<OrderDto>.Fail("Số lượng món phải lớn hơn 0."));

                foreach (var r in recipes.Where(x => x.MaMon == item.MaMon))
                {
                    neededIngredients[r.MaNL] = neededIngredients.GetValueOrDefault(r.MaNL) + (r.SoLuongCan * item.SoLuong);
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
                        return BadRequest(ApiResponse<OrderDto>.Fail(
                            $"Nguyên liệu '{nl.TenNL}' trong kho không đủ (Còn {nl.SoLuongTon:0.##} {nl.DonViTinh}, cần {requiredQty:0.##} {nl.DonViTinh}). Vui lòng giảm số lượng hoặc chọn món khác!"));
                    }
                }
            }

            // 2. Tạo hóa đơn và chi tiết hóa đơn ở trạng thái "Chờ xác nhận"
            var hoaDon = new HoaDon
            {
                NgayLap = DateTime.Now,
                MaBan = req.MaBan,
                MaKH = req.MaKH,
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
                if (!string.IsNullOrWhiteSpace(item.GhiChuThem))
                    noteParts.Add($"Ghi chú: {item.GhiChuThem.Trim()}");

                decimal donGiaMon = mon.DonGia + sizeExtra;
                tongTien += (donGiaMon + toppingPrice) * item.SoLuong;

                hoaDon.ChiTietHoaDons.Add(new ChiTietHoaDon
                {
                    MaMon = item.MaMon,
                    MonAn = mon,
                    SoLuong = item.SoLuong,
                    DonGia = donGiaMon,
                    GiaTopping = toppingPrice,
                    GhiChu = string.Join(" | ", noteParts)
                });
            }

            int brewingAhead = await _db.HoaDons.CountAsync(h =>
                h.TrangThaiDon == OrderStatus.DangPhaChe ||
                (h.TrangThaiDon == OrderStatus.DaThanhToan && !h.DaPhaCheXong));
            hoaDon.ThoiGianDuKienPhut = PrepTimeEstimator.EstimateWithQueue(hoaDon.ChiTietHoaDons, brewingAhead);
            hoaDon.TongTien = tongTien;
            bool tableStatusChanged = false;
            if (table.TrangThai == TableStatus.Trong)
            {
                table.TrangThai = TableStatus.DangPhucVu;
                tableStatusChanged = true;
            }

            _db.HoaDons.Add(hoaDon);
            await _db.SaveChangesAsync();

            var dto = await BuildOrderDtoAsync(hoaDon.MaHD);

            // 3. Đồng bộ trạng thái bàn nếu vừa chuyển từ Trống -> Đang phục vụ
            if (tableStatusChanged)
            {
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                {
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    TrangThai = table.TrangThai
                });
            }

            // 4. Đẩy đơn hàng mới qua SignalR xuống cả Client 2 (Quản lý/Thu ngân) và Client 3 (KDS Pha chế)
            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.ReceiveNewOrder, dto);
            await _hub.Clients.Group(SignalREvents.GroupKDS)
                .SendAsync(SignalREvents.ReceiveNewOrder, dto);

            Console.WriteLine($"[ORDER] Ban {table.TenBan} vua dat don #{hoaDon.MaHD} - Tong: {hoaDon.TongTien:N0}d - ETA: {hoaDon.ThoiGianDuKienPhut}p");

            return Ok(ApiResponse<OrderDto>.Ok(dto!, $"Đặt món thành công! Mã đơn #{hoaDon.MaHD} đã gửi xuống quầy (dự kiến ~{hoaDon.ThoiGianDuKienPhut} phút)."));
        }

        // Lấy danh sách đơn hàng của bàn hiện tại để khách theo dõi trạng thái
        [HttpGet("by-table/{maBan}")]
        public async Task<IActionResult> GetOrdersByTable(int maBan)
        {
            var recentCutoff = DateTime.Now.AddMinutes(-90);
            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                .Where(h => h.MaBan == maBan
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && (h.TrangThaiDon != OrderStatus.DaHuy || h.NgayLap >= recentCutoff))
                .OrderByDescending(h => h.NgayLap)
                .ToListAsync();

            var result = orders.Select(MapOrderDto).ToList();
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

            return Ok(ApiResponse<List<OrderDto>>.Ok(orders.Select(MapOrderDto).ToList()));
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
                        var hd = await _db.HoaDons
                            .Include(h => h.Ban)
                            .Include(h => h.KhachHang)
                            .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                            .FirstOrDefaultAsync(h => h.MaHD == maHD);

                        if (hd == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<OrderApprovalResultDto>.Fail("Không tìm thấy đơn hàng."));
                        }

                        if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<OrderApprovalResultDto>.Fail(
                                $"Đơn #{maHD} hiện đang ở trạng thái '{hd.TrangThaiDon}', không thể duyệt."));
                        }

                        // Tính tổng nguyên liệu tiêu hao (Món + Topping)
                        var neededIngredients = await ComputeOrderIngredientsAsync(hd.ChiTietHoaDons);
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
                        if (req?.MaNV.HasValue == true)
                            hd.MaNV = req.MaNV.Value;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        var dto = MapOrderDto(hd);

                        // 1. Đẩy sang màn hình KDS (Pha chế)
                        await _hub.Clients.Group(SignalREvents.GroupKDS)
                            .SendAsync(SignalREvents.PushToKDS, dto);

                        // 2. Báo tiến độ về Khách hàng tại bàn & đồng bộ Quầy
                        var statusEvt = new OrderStatusChangedEvent
                        {
                            MaHD = hd.MaHD,
                            MaBan = hd.MaBan,
                            TrangThaiDon = hd.TrangThaiDon,
                            ThoiGianDuKienPhut = dto.ThoiGianDuKienPhut,
                            ThoiGianDuKienXong = dto.ThoiGianDuKienXong,
                            DaPhaCheXong = false,
                            Message = $"Đã duyệt đơn #{hd.MaHD} ({dto.TenBan}) và chuyển sang Pha chế! Dự kiến xong sau ~{dto.ThoiGianDuKienPhut} phút."
                        };
                        await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan))
                            .SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);
                        await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                            .SendAsync(SignalREvents.UpdateOrderStatus, statusEvt);

                        // 3. Bắn cảnh báo tồn kho thấp nếu có nguyên liệu chạm ngưỡng MinStock
                        foreach (var alert in lowStockAlerts)
                        {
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
            var hd = await _db.HoaDons.Include(h => h.Ban).FirstOrDefaultAsync(h => h.MaHD == maHD);
            if (hd == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));

            if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                return BadRequest(ApiResponse<string>.Fail("Chỉ có thể từ chối đơn đang ở trạng thái Chờ xác nhận."));

            hd.TrangThaiDon = OrderStatus.DaHuy;
            hd.DaPhaCheXong = true;
            if (req?.MaNV.HasValue == true)
                hd.MaNV = req.MaNV.Value;
            await _db.SaveChangesAsync();

            await ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(hd.MaBan);

            string reason = string.IsNullOrWhiteSpace(req?.LyDo)
                ? "Quầy đã từ chối đơn (nguyên liệu tạm hết hoặc cần đổi món)."
                : $"Từ chối đơn #{hd.MaHD}: {req.LyDo.Trim()}";

            var evt = new OrderStatusChangedEvent
            {
                MaHD = hd.MaHD,
                MaBan = hd.MaBan,
                TrangThaiDon = hd.TrangThaiDon,
                DaPhaCheXong = true,
                Message = reason
            };

            await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);

            Console.WriteLine($"[REJECT] Don #{hd.MaHD} bi tu choi: {reason}");
            return Ok(ApiResponse<string>.Ok("OK", $"Đã từ chối đơn #{hd.MaHD} và gửi thông báo về {hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}"}."));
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
                        var hd = await _db.HoaDons
                            .Include(h => h.Ban)
                            .Include(h => h.ChiTietHoaDons)
                            .FirstOrDefaultAsync(h => h.MaHD == maHD);

                        if (hd == null)
                        {
                            await tx.RollbackAsync();
                            return NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));
                        }

                        if (hd.TrangThaiDon != OrderStatus.DangPhaChe)
                        {
                            await tx.RollbackAsync();
                            return BadRequest(ApiResponse<string>.Fail(
                                "Chỉ có thể hủy hoàn kho (Rollback) đối với đơn đang ở trạng thái Đang pha chế."));
                        }

                        var refundIngredients = await ComputeOrderIngredientsAsync(hd.ChiTietHoaDons);
                        foreach (int maNL in refundIngredients.Keys.OrderBy(id => id))
                        {
                            var nl = await _db.NguyenLieus
                                .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {maNL}")
                                .FirstOrDefaultAsync();
                            if (nl != null)
                                nl.SoLuongTon += refundIngredients[maNL];
                        }

                        hd.TrangThaiDon = OrderStatus.DaHuy;
                        hd.DaPhaCheXong = true;
                        if (req?.MaNV.HasValue == true)
                            hd.MaNV = req.MaNV.Value;

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        await ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(hd.MaBan);

                        string reason = string.IsNullOrWhiteSpace(req?.LyDo)
                            ? $"Đơn #{hd.MaHD} đã được Quầy hủy và hoàn trả nguyên liệu vào kho."
                            : $"Quầy đã hủy đơn #{hd.MaHD} (Lý do: {req.LyDo.Trim()}).";

                        var evt = new OrderStatusChangedEvent
                        {
                            MaHD = hd.MaHD,
                            MaBan = hd.MaBan,
                            TrangThaiDon = hd.TrangThaiDon,
                            DaPhaCheXong = true,
                            Message = reason
                        };

                        await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                        await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, evt);
                        await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);

                        Console.WriteLine($"[ROLLBACK] Don #{hd.MaHD} da huy va hoan kho ({refundIngredients.Count} nguyen lieu).");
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
            var hd = await _db.HoaDons.Include(h => h.Ban).FirstOrDefaultAsync(h => h.MaHD == maHD);
            if (hd == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy đơn hàng."));

            if (hd.TrangThaiDon != OrderStatus.ChoXacNhan)
                return BadRequest(ApiResponse<string>.Fail("Đơn hàng đang được pha chế hoặc đã hoàn thành, không thể hủy!"));

            hd.TrangThaiDon = OrderStatus.DaHuy;
            hd.DaPhaCheXong = true;
            await _db.SaveChangesAsync();

            await ReleaseTableIfNoActiveOrdersAndDisconnectedAsync(hd.MaBan);

            var evt = new OrderStatusChangedEvent
            {
                MaHD = hd.MaHD,
                MaBan = hd.MaBan,
                TrangThaiDon = hd.TrangThaiDon,
                DaPhaCheXong = true,
                Message = $"Khách tại {hd.Ban?.TenBan} đã hủy đơn #{hd.MaHD}"
            };

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, evt);

            return Ok(ApiResponse<string>.Ok("OK", $"Đã hủy đơn hàng #{hd.MaHD} thành công."));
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
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                {
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    TrangThai = table.TrangThai
                });
                Console.WriteLine($"[ORDER] Tu dong giai phong {table.TenBan} do da huy het don va khong con khach ket noi.");
            }
        }

        private async Task<Dictionary<int, decimal>> ComputeOrderIngredientsAsync(IEnumerable<ChiTietHoaDon> lines)
        {
            var lineList = lines.ToList();
            var needed = new Dictionary<int, decimal>();
            if (lineList.Count == 0) return needed;

            var monIds = lineList.Select(c => c.MaMon).Distinct().ToList();
            var recipes = await _db.CongThucDinhLuongs
                .Where(r => monIds.Contains(r.MaMon))
                .ToListAsync();

            var allToppings = await _db.Toppings.ToListAsync();
            var toppingRecipes = await _db.NguyenLieuToppings.ToListAsync();

            foreach (var line in lineList)
            {
                foreach (var r in recipes.Where(x => x.MaMon == line.MaMon))
                {
                    needed[r.MaNL] = needed.GetValueOrDefault(r.MaNL) + (r.SoLuongCan * line.SoLuong);
                }

                // Tách danh sách Topping đã ghi trong ChiTietHoaDon.GhiChu ("... | Topping: A, B | ...")
                if (!string.IsNullOrWhiteSpace(line.GhiChu))
                {
                    var parts = line.GhiChu.Split('|', StringSplitOptions.TrimEntries);
                    var topPart = parts.FirstOrDefault(p => p.StartsWith("Topping:", StringComparison.OrdinalIgnoreCase));
                    if (topPart != null)
                    {
                        var names = topPart["Topping:".Length..]
                            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

                        foreach (var name in names)
                        {
                            var tp = allToppings.FirstOrDefault(t => t.TenTopping.Equals(name, StringComparison.OrdinalIgnoreCase));
                            if (tp == null) continue;

                            foreach (var tr in toppingRecipes.Where(x => x.MaTopping == tp.MaTopping))
                            {
                                needed[tr.MaNL] = needed.GetValueOrDefault(tr.MaNL) + (tr.SoLuongCan * line.SoLuong);
                            }
                        }
                    }
                }
            }

            return needed;
        }

        private async Task<OrderDto?> BuildOrderDtoAsync(int maHD)
        {
            var hd = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                .FirstOrDefaultAsync(h => h.MaHD == maHD);

            return hd == null ? null : MapOrderDto(hd);
        }

        private static OrderDto MapOrderDto(HoaDon h)
        {
            var (etaMinutes, readyAt) = PrepTimeEstimator.ResolveForOrder(h);
            return new OrderDto
            {
                MaHD = h.MaHD,
                NgayLap = h.NgayLap,
                MaBan = h.MaBan,
                TenBan = h.Ban?.TenBan ?? $"Bàn {h.MaBan}",
                MaKH = h.MaKH,
                TenKH = h.KhachHang?.TenKH ?? "Khách lẻ",
                TongTien = h.TongTien,
                TienGiam = h.TienGiam,
                TrangThaiDon = h.TrangThaiDon,
                PhuongThucTT = h.PhuongThucTT,
                ThoiGianDuKienPhut = etaMinutes,
                ThoiGianDuKienXong = readyAt,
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
