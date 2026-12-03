using CafeServer.Data;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/reports")]
    public class ReportsController : ControllerBase
    {
        private readonly CafeDbContext _db;

        public ReportsController(CafeDbContext db)
        {
            _db = db;
        }

        [HttpGet("revenue")]
        public async Task<IActionResult> GetRevenueReport([FromQuery] DateTime? from, [FromQuery] DateTime? to)
        {
            DateTime fromDate = (from ?? DateTime.Today.AddDays(-6)).Date;
            DateTime toDate = (to ?? DateTime.Today).Date;

            if (fromDate > toDate)
                return BadRequest(ApiResponse<RevenueReportDto>.Fail("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc."));

            DateTime nextDay = toDate.AddDays(1);

            var rawOrders = await _db.HoaDons
                .Where(h => h.TrangThaiDon == OrderStatus.DaThanhToan
                         && h.NgayLap >= fromDate
                         && h.NgayLap < nextDay)
                .Select(h => new
                {
                    h.MaHD,
                    h.NgayLap,
                    h.TongTien,
                    h.TienGiam
                })
                .ToListAsync();

            var paidOrders = rawOrders
                .Select(h => new
                {
                    h.MaHD,
                    h.NgayLap,
                    NetRevenue = h.TongTien > h.TienGiam ? h.TongTien - h.TienGiam : 0m,
                    h.TienGiam
                })
                .ToList();

            decimal totalRevenue = paidOrders.Sum(o => o.NetRevenue);
            int totalOrders = paidOrders.Count;
            decimal totalDiscount = paidOrders.Sum(o => o.TienGiam);
            decimal avgValue = totalOrders > 0 ? Math.Round(totalRevenue / totalOrders, 0) : 0m;

            var byDate = paidOrders
                .GroupBy(o => o.NgayLap.Date)
                .ToDictionary(
                    g => g.Key,
                    g => new { Revenue = g.Sum(x => x.NetRevenue), Count = g.Count() });

            var dailyRevenues = new List<DailyRevenuePoint>();
            int spanDays = (toDate - fromDate).Days + 1;

            if (spanDays <= 62)
            {
                for (var day = fromDate; day <= toDate; day = day.AddDays(1))
                {
                    byDate.TryGetValue(day, out var stat);
                    dailyRevenues.Add(new DailyRevenuePoint
                    {
                        Date = day,
                        Label = day.ToString("dd/MM"),
                        Revenue = stat?.Revenue ?? 0m,
                        OrderCount = stat?.Count ?? 0
                    });
                }
            }
            else
            {
                foreach (var kv in byDate.OrderBy(k => k.Key))
                {
                    dailyRevenues.Add(new DailyRevenuePoint
                    {
                        Date = kv.Key,
                        Label = kv.Key.ToString("dd/MM/yy"),
                        Revenue = kv.Value.Revenue,
                        OrderCount = kv.Value.Count
                    });
                }
            }

            var rawOrderItems = await (
                from c in _db.ChiTietHoaDons
                join h in _db.HoaDons on c.MaHD equals h.MaHD
                join m in _db.MonAns on c.MaMon equals m.MaMon
                where h.TrangThaiDon == OrderStatus.DaThanhToan
                   && h.NgayLap >= fromDate
                   && h.NgayLap < nextDay
                select new
                {
                    c.MaMon,
                    m.TenMon,
                    c.SoLuong,
                    LineRevenue = (c.DonGia + c.GiaTopping) * c.SoLuong
                })
                .ToListAsync();

            var topItems = rawOrderItems
                .GroupBy(x => new { x.MaMon, x.TenMon })
                .Select(g => new TopSellingItemDto
                {
                    MaMon = g.Key.MaMon,
                    TenMon = g.Key.TenMon,
                    TongSoLuong = g.Sum(x => x.SoLuong),
                    DoanhThuMon = g.Sum(x => x.LineRevenue)
                })
                .OrderByDescending(x => x.TongSoLuong)
                .ThenByDescending(x => x.DoanhThuMon)
                .Take(10)
                .ToList();

            var report = new RevenueReportDto
            {
                FromDate = fromDate,
                ToDate = toDate,
                TongDoanhThu = totalRevenue,
                TongSoDon = totalOrders,
                GiaTriTrungBinh = avgValue,
                TongTienGiam = totalDiscount,
                DailyRevenues = dailyRevenues,
                TopSellingItems = topItems
            };

            return Ok(ApiResponse<RevenueReportDto>.Ok(report));
        }
    }
}
