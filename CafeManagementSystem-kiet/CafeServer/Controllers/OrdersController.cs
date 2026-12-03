using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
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

            var monIds = req.Items.Select(i => i.MaMon).Distinct().ToList();
            var monMap = await _db.MonAns.Where(m => monIds.Contains(m.MaMon)).ToDictionaryAsync(m => m.MaMon);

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

                var noteParts = new List<string> { $"Size {item.Size}", item.MucDa, item.MucDuong };
                if (toppingNames.Count > 0)
                    noteParts.Add($"Topping: {string.Join(", ", toppingNames)}");
                if (!string.IsNullOrWhiteSpace(item.GhiChuThem))
                    noteParts.Add($"Ghi chú: {item.GhiChuThem.Trim()}");

                decimal donGiaMon = mon.DonGia + sizeExtra;
                tongTien += (donGiaMon + toppingPrice) * item.SoLuong;

                hoaDon.ChiTietHoaDons.Add(new ChiTietHoaDon
                {
                    MaMon = item.MaMon,
                    SoLuong = item.SoLuong,
                    DonGia = donGiaMon,
                    GiaTopping = toppingPrice,
                    GhiChu = string.Join(" | ", noteParts)
                });
            }

            hoaDon.TongTien = tongTien;
            if (table.TrangThai == TableStatus.Trong)
                table.TrangThai = TableStatus.DangPhucVu;

            _db.HoaDons.Add(hoaDon);
            await _db.SaveChangesAsync();

            var dto = await BuildOrderDtoAsync(hoaDon.MaHD);

            // 3. Đẩy đơn hàng mới qua SignalR xuống Client 2 (Quản lý / Thu ngân)
            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.ReceiveNewOrder, dto);

            Console.WriteLine($"[ORDER] Ban {table.TenBan} vua dat don #{hoaDon.MaHD} - Tong: {hoaDon.TongTien:N0}d");

            return Ok(ApiResponse<OrderDto>.Ok(dto!, $"Đặt món thành công! Mã đơn #{hoaDon.MaHD} đã gửi xuống quầy."));
        }

        // Lấy danh sách đơn hàng của bàn hiện tại để khách theo dõi trạng thái
        [HttpGet("by-table/{maBan}")]
        public async Task<IActionResult> GetOrdersByTable(int maBan)
        {
            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .Where(h => h.MaBan == maBan && h.TrangThaiDon != OrderStatus.DaThanhToan)
                .OrderByDescending(h => h.NgayLap)
                .ToListAsync();

            var result = orders.Select(MapOrderDto).ToList();
            return Ok(ApiResponse<List<OrderDto>>.Ok(result));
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
            await _db.SaveChangesAsync();

            var evt = new OrderStatusChangedEvent
            {
                MaHD = hd.MaHD,
                MaBan = hd.MaBan,
                TrangThaiDon = hd.TrangThaiDon,
                Message = $"Khách tại {hd.Ban?.TenBan} đã hủy đơn #{hd.MaHD}"
            };

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, evt);

            return Ok(ApiResponse<string>.Ok("OK", $"Đã hủy đơn hàng #{hd.MaHD} thành công."));
        }

        private async Task<OrderDto?> BuildOrderDtoAsync(int maHD)
        {
            var hd = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .FirstOrDefaultAsync(h => h.MaHD == maHD);

            return hd == null ? null : MapOrderDto(hd);
        }

        private static OrderDto MapOrderDto(HoaDon h) => new()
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