using CafeServer.Data;
using CafeServer.Hubs;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1,3")]
    [Route("api/[controller]")]
    public class KdsController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;

        public KdsController(CafeDbContext db, IHubContext<CafeHub> hub)
        {
            _db = db;
            _hub = hub;
        }

        // UC11: Lấy danh sách đơn đang pha chế (FIFO: cũ nhất lên đầu)
        [HttpGet("queue")]
        public async Task<IActionResult> GetQueue()
        {
            var orders = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons)
                    .ThenInclude(c => c.MonAn)
                .Where(h => h.TrangThaiDon == OrderStatus.DangPhaChe)
                .OrderBy(h => h.NgayLap)
                .ThenBy(h => h.MaHD)
                .ToListAsync();

            var result = orders.Select(h => new KdsOrderCardDto
            {
                MaHD = h.MaHD,
                NgayLap = h.NgayLap,
                MaBan = h.MaBan,
                TenBan = h.Ban?.TenBan ?? $"Bàn {h.MaBan}",
                TenKH = h.KhachHang?.TenKH ?? "Khách lẻ",
                TrangThaiDon = h.TrangThaiDon,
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
            }).ToList();

            return Ok(ApiResponse<List<KdsOrderCardDto>>.Ok(result));
        }

        // UC11: Barista bấm hoàn thành pha chế -> đổi DaHoanThanh & bắn SignalR UpdateOrderStatus
        [HttpPost("complete/{maHD}")]
        public async Task<IActionResult> CompleteOrder(int maHD)
        {
            var hd = await _db.HoaDons
                .Include(h => h.Ban)
                .FirstOrDefaultAsync(h => h.MaHD == maHD);

            if (hd == null)
                return NotFound(ApiResponse<OrderStatusChangedEvent>.Fail("Không tìm thấy đơn hàng."));

            if (hd.TrangThaiDon != OrderStatus.DangPhaChe)
                return BadRequest(ApiResponse<OrderStatusChangedEvent>.Fail(
                    $"Đơn #{maHD} hiện đang ở trạng thái '{hd.TrangThaiDon}', chỉ có thể hoàn thành đơn đang pha chế."));

            hd.TrangThaiDon = OrderStatus.DaHoanThanh;
            await _db.SaveChangesAsync();

            string tenBan = hd.Ban?.TenBan ?? $"Bàn {hd.MaBan}";
            var evt = new OrderStatusChangedEvent
            {
                MaHD = hd.MaHD,
                MaBan = hd.MaBan,
                TrangThaiDon = hd.TrangThaiDon,
                Message = $"Đơn #{hd.MaHD} ({tenBan}) đã pha chế xong, sẵn sàng phục vụ!"
            };

            await _hub.Clients.Group(SignalREvents.TableGroup(hd.MaBan))
                .SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.UpdateOrderStatus, evt);
            await _hub.Clients.Group(SignalREvents.GroupKDS)
                .SendAsync(SignalREvents.UpdateOrderStatus, evt);

            Console.WriteLine($"[KDS] Don #{hd.MaHD} ({tenBan}) da hoan thanh pha che.");
            return Ok(ApiResponse<OrderStatusChangedEvent>.Ok(evt, $"Đã hoàn thành pha chế đơn #{hd.MaHD}."));
        }

        // UC11: Barista báo hết món -> cập nhật MONAN.TrangThai = 'HetHang', giữ nguyên đơn để Quầy xử lý
        [HttpPost("out-of-stock/{maMon}")]
        public async Task<IActionResult> ReportOutOfStock(int maMon, [FromBody] ReportOutOfStockRequest? req = null)
        {
            var mon = await _db.MonAns.FindAsync(maMon);
            if (mon == null)
                return NotFound(ApiResponse<ItemOutOfStockEvent>.Fail("Không tìm thấy món ăn."));

            if (mon.TrangThai != "HetHang")
            {
                mon.TrangThai = "HetHang";
                await _db.SaveChangesAsync();
            }

            var affectedOrders = await _db.HoaDons
                .Where(h => (h.TrangThaiDon == OrderStatus.DangPhaChe || h.TrangThaiDon == OrderStatus.ChoXacNhan)
                            && h.ChiTietHoaDons.Any(c => c.MaMon == maMon))
                .OrderBy(h => h.NgayLap)
                .Select(h => new { h.MaHD, h.MaBan, TenBan = h.Ban != null ? h.Ban.TenBan : $"Bàn {h.MaBan}" })
                .ToListAsync();

            var first = affectedOrders.FirstOrDefault();
            string reason = string.IsNullOrWhiteSpace(req?.LyDo) ? "" : $" ({req.LyDo.Trim()})";
            string affectedText = affectedOrders.Count > 0
                ? $" Ảnh hưởng {affectedOrders.Count} đơn: {string.Join(", ", affectedOrders.Select(o => $"#{o.MaHD} ({o.TenBan})"))}"
                : "";

            var evt = new ItemOutOfStockEvent
            {
                MaMon = mon.MaMon,
                TenMon = mon.TenMon,
                MaBan = first?.MaBan,
                TenBan = first?.TenBan,
                AffectedOrderIds = affectedOrders.Select(o => o.MaHD).ToList(),
                Message = $"KDS báo hết món '{mon.TenMon}'{reason}.{affectedText}",
                ThoiGianBao = DateTime.Now
            };

            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.NotifyItemOutOfStock, evt);
            await _hub.Clients.All
                .SendAsync(SignalREvents.RefreshMenu);

            Console.WriteLine($"[KDS] Bao het mon #{mon.MaMon} ({mon.TenMon}).");
            return Ok(ApiResponse<ItemOutOfStockEvent>.Ok(evt, $"Đã báo hết món '{mon.TenMon}' tới Quầy và cập nhật thực đơn."));
        }
    }
}
