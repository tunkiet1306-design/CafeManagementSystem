using CafeServer.Data;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1,2")]
    [Route("api/shift-reconciliation")]
    public class ShiftReconciliationController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly NotificationStoreService _notifications;

        public ShiftReconciliationController(CafeDbContext db, NotificationStoreService notifications)
        {
            _db = db;
            _notifications = notifications;
        }

        private sealed record PeriodSalesStats(
            decimal CashRevenue,
            decimal VietQrRevenue,
            decimal VnPayRevenue,
            decimal TotalRevenue,
            decimal TotalDiscount,
            int PaidCount,
            int CancelledCount,
            int CashCount,
            int VietQrCount,
            int VnPayCount);

        private async Task<PeriodSalesStats> ComputePeriodSalesAsync(DateTime fromTime, DateTime toTime, CancellationToken ct)
        {
            var orders = await _db.HoaDons
                .AsNoTracking()
                .Where(h => h.NgayLap >= fromTime && h.NgayLap <= toTime
                         && (h.TrangThaiDon == OrderStatus.DaThanhToan || h.TrangThaiDon == OrderStatus.DaHuy))
                .Select(h => new
                {
                    h.TrangThaiDon,
                    h.TongTien,
                    h.TienGiam,
                    h.PhuongThucTT
                })
                .ToListAsync(ct);

            decimal cashRev = 0m, vietQrRev = 0m, vnPayRev = 0m, totalDiscount = 0m;
            int paidCount = 0, cancelCount = 0, cashCnt = 0, vietQrCnt = 0, vnPayCnt = 0;

            foreach (var o in orders)
            {
                if (o.TrangThaiDon == OrderStatus.DaHuy)
                {
                    cancelCount++;
                    continue;
                }

                paidCount++;
                decimal net = o.TongTien > o.TienGiam ? o.TongTien - o.TienGiam : 0m;
                totalDiscount += o.TienGiam;

                string method = (o.PhuongThucTT ?? "TienMat").Trim();
                if (method.Equals("VietQR", StringComparison.OrdinalIgnoreCase))
                {
                    vietQrRev += net;
                    vietQrCnt++;
                }
                else if (method.Equals("VNPAY", StringComparison.OrdinalIgnoreCase))
                {
                    vnPayRev += net;
                    vnPayCnt++;
                }
                else
                {
                    cashRev += net;
                    cashCnt++;
                }
            }

            return new PeriodSalesStats(
                cashRev,
                vietQrRev,
                vnPayRev,
                cashRev + vietQrRev + vnPayRev,
                totalDiscount,
                paidCount,
                cancelCount,
                cashCnt,
                vietQrCnt,
                vnPayCnt);
        }

        private static ShiftReconciliationDto MapDto(GiaoCaDoiSoat entity, PeriodSalesStats? stats, bool useLiveStats)
        {
            decimal cashRev = useLiveStats && stats != null ? stats.CashRevenue : entity.DoanhThuTienMat;
            decimal vietQrRev = useLiveStats && stats != null ? stats.VietQrRevenue : entity.DoanhThuVietQR;
            decimal vnPayRev = useLiveStats && stats != null ? stats.VnPayRevenue : entity.DoanhThuVnPay;
            decimal totalRev = useLiveStats && stats != null ? stats.TotalRevenue : entity.TongDoanhThu;
            decimal totalDisc = useLiveStats && stats != null ? stats.TotalDiscount : entity.TongGiamGia;
            int paidCount = useLiveStats && stats != null ? stats.PaidCount : entity.SoDonDaThanhToan;
            int cancelCount = useLiveStats && stats != null ? stats.CancelledCount : entity.SoDonHuy;
            decimal expectedCash = useLiveStats ? entity.QuyDauCa + cashRev : entity.TienMatKyVong;

            return new ShiftReconciliationDto
            {
                MaGiaoCa = entity.MaGiaoCa,
                MaChamCong = entity.MaChamCong,
                MaNV = entity.MaNV,
                TenNV = entity.NhanVien?.HoTen ?? $"NV #{entity.MaNV}",
                ChucVu = entity.NhanVien?.ChucVu ?? string.Empty,
                TenCa = entity.TenCa,
                ThoiGianMo = entity.ThoiGianMo,
                ThoiGianDong = entity.ThoiGianDong,
                QuyDauCa = entity.QuyDauCa,
                DoanhThuTienMat = cashRev,
                DoanhThuVietQR = vietQrRev,
                DoanhThuVnPay = vnPayRev,
                TongDoanhThu = totalRev,
                TongGiamGia = totalDisc,
                SoDonDaThanhToan = paidCount,
                SoDonHuy = cancelCount,
                SoDonTienMat = stats?.CashCount ?? 0,
                SoDonVietQR = stats?.VietQrCount ?? 0,
                SoDonVnPay = stats?.VnPayCount ?? 0,
                TienMatKyVong = expectedCash,
                TienMatThucTe = entity.TienMatThucTe,
                ChenhLech = entity.ChenhLech,
                TrangThai = entity.TrangThai,
                GhiChu = entity.GhiChu,
                NguoiNhanCa = entity.NguoiNhanCa
            };
        }

        [HttpGet("current")]
        public async Task<IActionResult> GetCurrent(CancellationToken ct)
        {
            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (callerId == null)
                return Unauthorized(ApiResponse<ShiftReconciliationCurrentDto>.Fail("Phiên đăng nhập không hợp lệ."));

            DateTime now = DateTime.Now;
            var openSession = await _db.GiaoCaDoiSoats
                .AsNoTracking()
                .Include(g => g.NhanVien)
                .Where(g => g.TrangThai == "DangMo")
                .OrderByDescending(g => g.ThoiGianMo)
                .FirstOrDefaultAsync(ct);

            var lastClosed = await _db.GiaoCaDoiSoats
                .AsNoTracking()
                .Include(g => g.NhanVien)
                .Where(g => g.TrangThai == "DaChot")
                .OrderByDescending(g => g.ThoiGianDong ?? g.ThoiGianMo)
                .FirstOrDefaultAsync(ct);

            ShiftReconciliationDto? currentDto = null;
            if (openSession != null)
            {
                var liveStats = await ComputePeriodSalesAsync(openSession.ThoiGianMo, now, ct);
                currentDto = MapDto(openSession, liveStats, useLiveStats: true);
            }

            ShiftReconciliationDto? lastClosedDto = null;
            if (lastClosed != null)
            {
                var closedStats = await ComputePeriodSalesAsync(lastClosed.ThoiGianMo, lastClosed.ThoiGianDong ?? lastClosed.ThoiGianMo, ct);
                lastClosedDto = MapDto(lastClosed, closedStats, useLiveStats: false);
            }

            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == callerId.Value, ct);
            var openAttendance = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == callerId.Value && c.ThoiGianCheckOut == null && c.NgayLam >= now.Date)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync(ct);

            string suggestedShift = openAttendance?.TenCa
                ?? ShiftSchedules.ResolveBestActiveShift(nv?.CaLamViec, now).Name;
            decimal suggestedFloat = lastClosed?.TienMatThucTe is > 0 ? lastClosed.TienMatThucTe.Value : 500_000m;

            return Ok(ApiResponse<ShiftReconciliationCurrentDto>.Ok(new ShiftReconciliationCurrentDto
            {
                CurrentOpenSession = currentDto,
                LastClosedSession = lastClosedDto,
                SuggestedOpeningFloat = suggestedFloat,
                SuggestedShiftName = suggestedShift
            }));
        }

        [HttpPost("open")]
        public async Task<IActionResult> OpenSession([FromBody] OpenShiftCashSessionRequest req, CancellationToken ct)
        {
            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (callerId == null)
                return Unauthorized(ApiResponse<ShiftReconciliationDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (req.QuyDauCa < 0m || req.QuyDauCa > 100_000_000m)
                return BadRequest(ApiResponse<ShiftReconciliationDto>.Fail("Quỹ tiền mặt đầu ca phải từ 0 đến 100.000.000 đ."));

            GiaoCaDoiSoat? created = null;
            NhanVien? staff = null;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                created = null;
                staff = null;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                try
                {
                    var existingOpen = await _db.GiaoCaDoiSoats
                        .FromSqlRaw("SELECT * FROM [dbo].[GIAOCA_DOISOAT] WITH (UPDLOCK, HOLDLOCK) WHERE [TrangThai] = N'DangMo'")
                        .Include(g => g.NhanVien)
                        .FirstOrDefaultAsync(ct);

                    if (existingOpen != null)
                    {
                        await tx.RollbackAsync(ct);
                        string opener = existingOpen.NhanVien?.HoTen ?? $"NV #{existingOpen.MaNV}";
                        earlyFail = Conflict(ApiResponse<ShiftReconciliationDto>.Fail(
                            $"Quầy thu ngân đang có ca '{existingOpen.TenCa}' mở từ {existingOpen.ThoiGianMo:HH:mm dd/MM} bởi {opener}. Vui lòng chốt giao ca hiện tại trước khi mở ca mới!"));
                        return;
                    }

                    staff = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == callerId.Value, ct);
                    if (staff == null || !staff.TrangThai)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = Unauthorized(ApiResponse<ShiftReconciliationDto>.Fail("Tài khoản nhân viên không hợp lệ hoặc đã bị khóa."));
                        return;
                    }

                    DateTime now = DateTime.Now;
                    var activeShift = await _db.ChamCongCas.AsNoTracking()
                        .Where(c => c.MaNV == callerId.Value && c.ThoiGianCheckOut == null && c.NgayLam >= now.Date)
                        .OrderByDescending(c => c.ThoiGianCheckIn)
                        .FirstOrDefaultAsync(ct);

                    string tenCa = !string.IsNullOrWhiteSpace(req.TenCa)
                        ? req.TenCa.Trim()
                        : (activeShift?.TenCa ?? ShiftSchedules.ResolveBestActiveShift(staff.CaLamViec, now).Name);
                    if (tenCa.Length > 50) tenCa = tenCa[..50];

                    string? ghiChu = string.IsNullOrWhiteSpace(req.GhiChu) ? null : req.GhiChu.Trim();
                    if (ghiChu != null && ghiChu.Length > 500) ghiChu = ghiChu[..500];

                    created = new GiaoCaDoiSoat
                    {
                        MaChamCong = activeShift?.MaChamCong,
                        MaNV = callerId.Value,
                        TenCa = tenCa,
                        ThoiGianMo = now,
                        QuyDauCa = req.QuyDauCa,
                        TienMatKyVong = req.QuyDauCa,
                        TrangThai = "DangMo",
                        GhiChu = ghiChu
                    };

                    _db.GiaoCaDoiSoats.Add(created);
                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);

                    created.NhanVien = staff;
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            await _notifications.SaveAsync(
                "Admin",
                "Mở ca quầy thu ngân",
                $"{staff!.HoTen} đã mở ca quầy ({created!.TenCa}) với quỹ tiền mặt đầu ca {created.QuyDauCa:N0} đ lúc {created.ThoiGianMo:HH:mm}.",
                "Info",
                "reconciliation");

            Console.WriteLine($"[SHIFT-CASH] Open #{created.MaGiaoCa} ({created.TenCa}) by NV #{staff.MaNV} ({staff.HoTen}) Float={created.QuyDauCa:N0}d");

            return Ok(ApiResponse<ShiftReconciliationDto>.Ok(
                MapDto(created, null, useLiveStats: false),
                $"Đã mở quầy thu ngân ({created.TenCa}) với quỹ đầu ca {created.QuyDauCa:N0} đ."));
        }

        [HttpPost("close")]
        public async Task<IActionResult> CloseSession([FromBody] CloseShiftCashSessionRequest req, CancellationToken ct)
        {
            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (callerId == null)
                return Unauthorized(ApiResponse<ShiftReconciliationDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (req.TienMatThucTe < 0m || req.TienMatThucTe > 500_000_000m)
                return BadRequest(ApiResponse<ShiftReconciliationDto>.Fail("Số tiền mặt kiểm đếm thực tế không hợp lệ (0 – 500.000.000 đ)."));

            GiaoCaDoiSoat? closedEntity = null;
            PeriodSalesStats? finalStats = null;
            NhanVien? closer = null;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                closedEntity = null;
                finalStats = null;
                closer = null;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                try
                {
                    GiaoCaDoiSoat? session;
                    if (req.MaGiaoCa.HasValue && req.MaGiaoCa.Value > 0)
                    {
                        session = await _db.GiaoCaDoiSoats
                            .FromSqlInterpolated($"SELECT * FROM [dbo].[GIAOCA_DOISOAT] WITH (UPDLOCK, ROWLOCK) WHERE [MaGiaoCa] = {req.MaGiaoCa.Value}")
                            .Include(g => g.NhanVien)
                            .FirstOrDefaultAsync(ct);
                    }
                    else
                    {
                        session = await _db.GiaoCaDoiSoats
                            .FromSqlRaw("SELECT TOP 1 * FROM [dbo].[GIAOCA_DOISOAT] WITH (UPDLOCK, ROWLOCK) WHERE [TrangThai] = N'DangMo' ORDER BY [ThoiGianMo] DESC")
                            .Include(g => g.NhanVien)
                            .FirstOrDefaultAsync(ct);
                    }

                    if (session == null)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = NotFound(ApiResponse<ShiftReconciliationDto>.Fail("Không tìm thấy ca thu ngân đang mở để chốt giao ca."));
                        return;
                    }

                    if (!string.Equals(session.TrangThai, "DangMo", StringComparison.OrdinalIgnoreCase))
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = Conflict(ApiResponse<ShiftReconciliationDto>.Fail($"Ca giao nhận #{session.MaGiaoCa} đã được chốt trước đó lúc {session.ThoiGianDong:HH:mm dd/MM}."));
                        return;
                    }

                    closer = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == callerId.Value, ct);
                    DateTime closeTime = DateTime.Now;
                    finalStats = await ComputePeriodSalesAsync(session.ThoiGianMo, closeTime, ct);

                    decimal expectedCash = session.QuyDauCa + finalStats.CashRevenue;
                    decimal discrepancy = req.TienMatThucTe - expectedCash;

                    session.ThoiGianDong = closeTime;
                    session.DoanhThuTienMat = finalStats.CashRevenue;
                    session.DoanhThuVietQR = finalStats.VietQrRevenue;
                    session.DoanhThuVnPay = finalStats.VnPayRevenue;
                    session.TongDoanhThu = finalStats.TotalRevenue;
                    session.TongGiamGia = finalStats.TotalDiscount;
                    session.SoDonDaThanhToan = finalStats.PaidCount;
                    session.SoDonHuy = finalStats.CancelledCount;
                    session.TienMatKyVong = expectedCash;
                    session.TienMatThucTe = req.TienMatThucTe;
                    session.ChenhLech = discrepancy;
                    session.TrangThai = "DaChot";

                    string? receiver = string.IsNullOrWhiteSpace(req.NguoiNhanCa) ? null : req.NguoiNhanCa.Trim();
                    if (receiver != null && receiver.Length > 100) receiver = receiver[..100];
                    session.NguoiNhanCa = receiver;

                    string? closeNote = string.IsNullOrWhiteSpace(req.GhiChu) ? null : req.GhiChu.Trim();
                    if (closer != null && closer.MaNV != session.MaNV)
                    {
                        string closedByTag = $"Chốt bởi: {closer.HoTen}";
                        closeNote = string.IsNullOrWhiteSpace(closeNote) ? closedByTag : $"{closedByTag} | {closeNote}";
                    }
                    if (!string.IsNullOrWhiteSpace(closeNote))
                    {
                        string combined = string.IsNullOrWhiteSpace(session.GhiChu)
                            ? closeNote
                            : $"{session.GhiChu} | Chốt ca: {closeNote}";
                        session.GhiChu = combined.Length > 500 ? combined[..500] : combined;
                    }

                    await _db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    closedEntity = session;
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            decimal diff = closedEntity!.ChenhLech ?? 0m;
            string diffLabel = diff == 0m
                ? "Khớp quỹ 100%"
                : (diff > 0m ? $"Thừa +{diff:N0} đ" : $"Thiếu {diff:N0} đ");
            string staffName = closedEntity.NhanVien?.HoTen ?? closer?.HoTen ?? $"NV #{closedEntity.MaNV}";

            await _notifications.SaveAsync(
                "Admin",
                diff == 0m ? "Chốt giao ca (Khớp quỹ)" : "Cảnh báo lệch quỹ giao ca",
                $"Biên bản #{closedEntity.MaGiaoCa} ({closedEntity.TenCa} • {staffName}): Doanh thu {closedEntity.TongDoanhThu:N0} đ ({closedEntity.SoDonDaThanhToan} đơn) • Kỳ vọng {closedEntity.TienMatKyVong:N0} đ • Thực đếm {closedEntity.TienMatThucTe:N0} đ • {diffLabel}.",
                diff == 0m ? "Success" : "Warning",
                "reconciliation");

            Console.WriteLine($"[SHIFT-CASH] Closed #{closedEntity.MaGiaoCa} ({closedEntity.TenCa}) Rev={closedEntity.TongDoanhThu:N0}d ExpectedCash={closedEntity.TienMatKyVong:N0}d Actual={closedEntity.TienMatThucTe:N0}d Diff={diff:N0}d");

            return Ok(ApiResponse<ShiftReconciliationDto>.Ok(
                MapDto(closedEntity, finalStats, useLiveStats: false),
                $"Đã chốt biên bản giao ca #{closedEntity.MaGiaoCa} ({closedEntity.TenCa}) — {diffLabel}."));
        }

        [HttpGet("history")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> GetHistory(
            [FromQuery] DateTime? from,
            [FromQuery] DateTime? to,
            [FromQuery] int? maNV,
            [FromQuery] bool onlyDiscrepancy = false,
            CancellationToken ct = default)
        {
            DateTime fromDate = (from ?? DateTime.Today.AddDays(-30)).Date;
            DateTime toDate = (to ?? DateTime.Today).Date;
            if (fromDate > toDate)
                return BadRequest(ApiResponse<List<ShiftReconciliationDto>>.Fail("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc."));

            DateTime nextDay = toDate.AddDays(1);
            var query = _db.GiaoCaDoiSoats
                .AsNoTracking()
                .Include(g => g.NhanVien)
                .Where(g => g.ThoiGianMo >= fromDate && g.ThoiGianMo < nextDay);

            if (maNV.HasValue && maNV.Value > 0)
                query = query.Where(g => g.MaNV == maNV.Value);

            if (onlyDiscrepancy)
                query = query.Where(g => g.ChenhLech != null && g.ChenhLech != 0m);

            var list = await query
                .OrderByDescending(g => g.ThoiGianMo)
                .Take(500)
                .ToListAsync(ct);

            var result = list.Select(g => MapDto(g, null, useLiveStats: false)).ToList();
            return Ok(ApiResponse<List<ShiftReconciliationDto>>.Ok(result));
        }

        [HttpGet("{maGiaoCa}")]
        public async Task<IActionResult> GetDetail(int maGiaoCa, CancellationToken ct)
        {
            int? callerId = CallerClaimsHelper.GetUserId(User);
            int roleId = CallerClaimsHelper.GetRoleId(User);
            if (callerId == null)
                return Unauthorized(ApiResponse<ShiftReconciliationDto>.Fail("Phiên đăng nhập không hợp lệ."));

            var entity = await _db.GiaoCaDoiSoats
                .AsNoTracking()
                .Include(g => g.NhanVien)
                .FirstOrDefaultAsync(g => g.MaGiaoCa == maGiaoCa, ct);

            if (entity == null)
                return NotFound(ApiResponse<ShiftReconciliationDto>.Fail("Không tìm thấy biên bản giao ca."));

            if (roleId != 1 && entity.MaNV != callerId.Value && entity.ThoiGianMo.Date != DateTime.Today)
                return StatusCode(403, ApiResponse<ShiftReconciliationDto>.Fail("Bạn chỉ có thể xem biên bản giao ca của mình hoặc trong ngày hôm nay."));

            DateTime endAt = entity.TrangThai == "DaChot" ? (entity.ThoiGianDong ?? entity.ThoiGianMo) : DateTime.Now;
            var stats = await ComputePeriodSalesAsync(entity.ThoiGianMo, endAt, ct);
            return Ok(ApiResponse<ShiftReconciliationDto>.Ok(MapDto(entity, stats, useLiveStats: entity.TrangThai == "DangMo")));
        }
    }
}
