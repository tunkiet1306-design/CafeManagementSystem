using CafeServer.Data;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1")]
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

            var rawOrders = await (
                from h in _db.HoaDons
                join b in _db.Bans on h.MaBan equals b.MaBan into bJoin
                from b in bJoin.DefaultIfEmpty()
                join kh in _db.KhachHangs on h.MaKH equals kh.MaKH into khJoin
                from kh in khJoin.DefaultIfEmpty()
                join nv in _db.NhanViens on h.MaNV equals nv.MaNV into nvJoin
                from nv in nvJoin.DefaultIfEmpty()
                where h.TrangThaiDon == OrderStatus.DaThanhToan
                   && h.NgayLap >= fromDate
                   && h.NgayLap < nextDay
                orderby h.NgayLap descending
                select new
                {
                    h.MaHD,
                    h.NgayLap,
                    TenBan = b != null ? b.TenBan : "Mang về",
                    KhachHang = kh != null ? kh.TenKH : "Khách lẻ",
                    ThuNgan = nv != null ? nv.HoTen : "Thu ngân",
                    h.TongTien,
                    h.TienGiam,
                    PhuongThucTT = h.PhuongThucTT ?? "TienMat",
                    h.MaKM
                })
                .ToListAsync();

            var paidOrders = rawOrders
                .Select(h => new
                {
                    h.MaHD,
                    h.NgayLap,
                    h.TenBan,
                    h.KhachHang,
                    h.ThuNgan,
                    h.TongTien,
                    NetRevenue = h.TongTien > h.TienGiam ? h.TongTien - h.TienGiam : 0m,
                    h.TienGiam,
                    h.PhuongThucTT,
                    h.MaKM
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

            var staffList = await _db.NhanViens
                .AsNoTracking()
                .OrderBy(nv => nv.RoleID)
                .ThenBy(nv => nv.MaNV)
                .ToListAsync();

            var shiftsInRange = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.NgayLam >= fromDate && c.NgayLam <= toDate)
                .Select(c => new
                {
                    c.MaNV,
                    c.SoPhutTre,
                    c.ThoiGianCheckOut,
                    c.SoPhutLamThucTe,
                    c.LuongCa,
                    c.TienThuong
                })
                .ToListAsync();

            var shiftsByStaff = shiftsInRange
                .GroupBy(c => c.MaNV)
                .ToDictionary(g => g.Key, g => g.ToList());

            // Tính lương theo thời gian làm việc thực tế (từ giờ vào đến giờ ra trong khung ca chuẩn) + thưởng chuyên cần
            var staffPayrolls = staffList.Select(nv =>
            {
                var records = shiftsByStaff.GetValueOrDefault(nv.MaNV);
                int soCa = records?.Count ?? 0;
                int tongPhut = records?.Sum(r => r.SoPhutLamThucTe) ?? 0;
                int dungGio = records?.Count(r => r.SoPhutTre <= 5) ?? 0;
                int diTre = records?.Count(r => r.SoPhutTre > 5) ?? 0;
                int chuaCheckOut = records?.Count(r => r.ThoiGianCheckOut == null) ?? 0;
                decimal tongLuongCa = records?.Sum(r => r.LuongCa) ?? 0m;
                decimal tongThuong = records?.Sum(r => r.TienThuong) ?? 0m;

                return new StaffPayrollSummaryDto
                {
                    MaNV = nv.MaNV,
                    HoTen = nv.HoTen,
                    ChucVu = nv.ChucVu,
                    CaLamViec = nv.CaLamViec,
                    LuongTheoCa = nv.LuongTheoCa,
                    LuongTheoGio = nv.LuongTheoGio,
                    SoCaLam = soCa,
                    TongPhutLamThucTe = tongPhut,
                    SoCaDungGioHoacSom = dungGio,
                    SoCaDiTre = diTre,
                    SoCaChuaCheckOut = chuaCheckOut,
                    TongLuongCa = tongLuongCa,
                    TongThuong = tongThuong,
                    TongThucLanh = tongLuongCa + tongThuong
                };
            }).ToList();

            decimal totalStaffPayroll = staffPayrolls.Sum(s => s.TongThucLanh);
            decimal totalStaffBonus = staffPayrolls.Sum(s => s.TongThuong);

            var report = new RevenueReportDto
            {
                FromDate = fromDate,
                ToDate = toDate,
                TongDoanhThu = totalRevenue,
                TongSoDon = totalOrders,
                GiaTriTrungBinh = avgValue,
                TongTienGiam = totalDiscount,
                TongLuongNhanVien = totalStaffPayroll,
                TongThuongNhanVien = totalStaffBonus,
                LoiNhuanUocTinh = totalRevenue - totalStaffPayroll,
                DailyRevenues = dailyRevenues,
                TopSellingItems = topItems,
                PaidInvoices = paidOrders.Select(o => new PaidInvoiceRowDto
                {
                    MaHD = o.MaHD,
                    NgayLap = o.NgayLap,
                    TenBan = o.TenBan,
                    KhachHang = o.KhachHang,
                    ThuNgan = o.ThuNgan,
                    TongTien = o.TongTien,
                    TienGiam = o.TienGiam,
                    ThucThu = o.NetRevenue,
                    PhuongThucTT = o.PhuongThucTT,
                    MaKM = o.MaKM
                }).ToList(),
                StaffPayrolls = staffPayrolls
            };

            return Ok(ApiResponse<RevenueReportDto>.Ok(report));
        }
    }
}
