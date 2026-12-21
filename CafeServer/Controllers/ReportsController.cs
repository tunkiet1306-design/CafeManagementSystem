using CafeServer.Data;
using CafeServer.Services;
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

        private static bool MatchesShiftWindow(DateTime timestamp, ShiftSchedules.ShiftDefinition shiftDef)
        {
            TimeSpan tod = timestamp.TimeOfDay;
            // Ca Tối (18:00 - 22:00) lấy thêm các đơn kết bill trễ sau 22:00 trong ngày
            if (shiftDef.EndTime >= new TimeSpan(22, 0, 0))
                return tod >= shiftDef.StartTime;
            return tod >= shiftDef.StartTime && tod < shiftDef.EndTime;
        }

        private static decimal ComputeShiftPayrollWeight(string? recordShiftName, ShiftSchedules.ShiftDefinition filterShift)
        {
            if (string.IsNullOrWhiteSpace(recordShiftName)) return 0m;
            if (recordShiftName.Equals(filterShift.Name, StringComparison.OrdinalIgnoreCase))
                return 1.0m;

            if (ShiftSchedules.TryResolveKnownShift(recordShiftName, out var recDef) &&
                ShiftSchedules.HasTimeOverlap(recDef, filterShift))
            {
                TimeSpan overlapStart = recDef.StartTime > filterShift.StartTime ? recDef.StartTime : filterShift.StartTime;
                TimeSpan overlapEnd = recDef.EndTime < filterShift.EndTime ? recDef.EndTime : filterShift.EndTime;
                double recHours = Math.Max(1.0, (recDef.EndTime - recDef.StartTime).TotalHours);
                double ovHours = Math.Max(0.0, (overlapEnd - overlapStart).TotalHours);
                return (decimal)(ovHours / recHours);
            }

            return 0m;
        }

        [HttpGet("revenue")]
        public async Task<IActionResult> GetRevenueReport(
            [FromQuery] DateTime? from,
            [FromQuery] DateTime? to,
            [FromQuery] string? shift,
            CancellationToken ct = default)
        {
            DateTime fromDate = (from ?? DateTime.Today.AddDays(-6)).Date;
            DateTime toDate = (to ?? DateTime.Today).Date;

            if (fromDate > toDate)
                return BadRequest(ApiResponse<RevenueReportDto>.Fail("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc."));

            ShiftSchedules.ShiftDefinition? activeShiftFilter = null;
            string shiftFilterLabel = "Tất cả";
            if (!string.IsNullOrWhiteSpace(shift) &&
                !shift.Equals("TatCa", StringComparison.OrdinalIgnoreCase) &&
                !shift.Equals("Tất cả", StringComparison.OrdinalIgnoreCase) &&
                !shift.Equals("All", StringComparison.OrdinalIgnoreCase) &&
                ShiftSchedules.TryResolveKnownShift(shift, out var parsedShift))
            {
                activeShiftFilter = parsedShift;
                shiftFilterLabel = parsedShift.Name;
            }

            DateTime nextDay = toDate.AddDays(1);

            var rawOrders = await (
                from h in _db.HoaDons.AsNoTracking()
                join b in _db.Bans.AsNoTracking() on h.MaBan equals b.MaBan into bJoin
                from b in bJoin.DefaultIfEmpty()
                join kh in _db.KhachHangs.AsNoTracking() on h.MaKH equals kh.MaKH into khJoin
                from kh in khJoin.DefaultIfEmpty()
                join nv in _db.NhanViens.AsNoTracking() on h.MaNV equals nv.MaNV into nvJoin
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
                .ToListAsync(ct);

            var filteredOrders = activeShiftFilter != null
                ? rawOrders.Where(h => MatchesShiftWindow(h.NgayLap, activeShiftFilter)).ToList()
                : rawOrders;

            var paidOrders = filteredOrders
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

            // Tính Giá vốn nguyên liệu (COGS) chính xác theo công thức định lượng (có hệ số Size L 1.3x + Topping)
            var paidOrderIdSet = paidOrders.Select(o => o.MaHD).ToHashSet();
            var rawOrderItems = await (
                from c in _db.ChiTietHoaDons.AsNoTracking()
                join h in _db.HoaDons.AsNoTracking() on c.MaHD equals h.MaHD
                join m in _db.MonAns.AsNoTracking() on c.MaMon equals m.MaMon
                where h.TrangThaiDon == OrderStatus.DaThanhToan
                   && h.NgayLap >= fromDate
                   && h.NgayLap < nextDay
                select new
                {
                    c.MaHD,
                    c.MaMon,
                    m.TenMon,
                    c.SoLuong,
                    c.GhiChu,
                    LineRevenue = (c.DonGia + c.GiaTopping) * c.SoLuong
                })
                .ToListAsync(ct);

            var filteredOrderItems = activeShiftFilter != null
                ? rawOrderItems.Where(x => paidOrderIdSet.Contains(x.MaHD)).ToList()
                : rawOrderItems;

            var usageCatalog = await OrderIngredientHelper.LoadUsageCatalogAsync(_db, ct);

            decimal totalCogsRaw = 0m;
            var itemCostAccumulator = new Dictionary<int, (string TenMon, int Qty, decimal Rev, decimal Cost)>();

            foreach (var line in filteredOrderItems)
            {
                decimal lineCost = usageCatalog.ComputeLineCost(line.MaMon, line.SoLuong, line.GhiChu);
                totalCogsRaw += lineCost;

                if (itemCostAccumulator.TryGetValue(line.MaMon, out var cur))
                {
                    itemCostAccumulator[line.MaMon] = (cur.TenMon, cur.Qty + line.SoLuong, cur.Rev + line.LineRevenue, cur.Cost + lineCost);
                }
                else
                {
                    itemCostAccumulator[line.MaMon] = (line.TenMon, line.SoLuong, line.LineRevenue, lineCost);
                }
            }

            decimal totalCogs = Math.Round(totalCogsRaw, 0, MidpointRounding.AwayFromZero);
            decimal grossProfit = totalRevenue - totalCogs;
            decimal cogsRatioPct = totalRevenue > 0m
                ? Math.Round((totalCogs / totalRevenue) * 100m, 1, MidpointRounding.AwayFromZero)
                : 0m;

            var topItems = itemCostAccumulator
                .Select(kv =>
                {
                    decimal itemCogs = Math.Round(kv.Value.Cost, 0, MidpointRounding.AwayFromZero);
                    return new TopSellingItemDto
                    {
                        MaMon = kv.Key,
                        TenMon = kv.Value.TenMon,
                        TongSoLuong = kv.Value.Qty,
                        DoanhThuMon = kv.Value.Rev,
                        GiaVonMon = itemCogs,
                        LoiNhuanGopMon = kv.Value.Rev - itemCogs
                    };
                })
                .OrderByDescending(x => x.TongSoLuong)
                .ThenByDescending(x => x.DoanhThuMon)
                .Take(10)
                .ToList();

            var staffList = await _db.NhanViens
                .AsNoTracking()
                .OrderBy(nv => nv.RoleID)
                .ThenBy(nv => nv.MaNV)
                .ToListAsync(ct);

            var shiftsInRange = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.NgayLam >= fromDate && c.NgayLam <= toDate)
                .Select(c => new
                {
                    c.MaNV,
                    c.TenCa,
                    c.SoPhutTre,
                    c.ThoiGianCheckOut,
                    c.SoPhutLamThucTe,
                    c.LuongCa,
                    c.TienThuong
                })
                .ToListAsync(ct);

            var weightedShiftsByStaff = shiftsInRange
                .Select(c => new
                {
                    Record = c,
                    Weight = activeShiftFilter == null ? 1.0m : ComputeShiftPayrollWeight(c.TenCa, activeShiftFilter)
                })
                .Where(x => x.Weight > 0m)
                .GroupBy(x => x.Record.MaNV)
                .ToDictionary(g => g.Key, g => g.ToList());

            var staffPayrolls = staffList.Select(nv =>
            {
                var records = weightedShiftsByStaff.GetValueOrDefault(nv.MaNV);
                int soCa = records?.Count ?? 0;
                int tongPhut = records != null ? (int)Math.Round(records.Sum(r => r.Record.SoPhutLamThucTe * r.Weight)) : 0;
                int dungGio = records?.Count(r => r.Record.SoPhutTre <= 5) ?? 0;
                int diTre = records?.Count(r => r.Record.SoPhutTre > 5) ?? 0;
                int chuaCheckOut = records?.Count(r => r.Record.ThoiGianCheckOut == null) ?? 0;
                decimal tongLuongCa = records != null ? Math.Round(records.Sum(r => r.Record.LuongCa * r.Weight), 0, MidpointRounding.AwayFromZero) : 0m;
                decimal tongThuong = records != null ? Math.Round(records.Sum(r => r.Record.TienThuong * r.Weight), 0, MidpointRounding.AwayFromZero) : 0m;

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
            decimal netProfit = totalRevenue - totalCogs - totalStaffPayroll;

            var report = new RevenueReportDto
            {
                FromDate = fromDate,
                ToDate = toDate,
                ShiftFilter = shiftFilterLabel,
                TongDoanhThu = totalRevenue,
                TongSoDon = totalOrders,
                GiaTriTrungBinh = avgValue,
                TongTienGiam = totalDiscount,
                TongGiaVonNguyenLieu = totalCogs,
                LoiNhuanGop = grossProfit,
                TyLeGiaVonPhanTram = cogsRatioPct,
                TongLuongNhanVien = totalStaffPayroll,
                TongThuongNhanVien = totalStaffBonus,
                LoiNhuanRong = netProfit,
                LoiNhuanUocTinh = netProfit,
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
