using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1,2,3")]
    [Route("api/shifts")]
    public class ShiftsController : ControllerBase
    {
        private const int MaxBase64PhotoLength = 600_000; // ~450KB ảnh JPEG nén
        private const string UploadPhotoTag = "[Ảnh tải lên]";

        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly StaffPresenceRegistry _presence;
        private readonly NotificationStoreService _notifications;

        public ShiftsController(
            CafeDbContext db,
            IHubContext<CafeHub> hub,
            StaffPresenceRegistry presence,
            NotificationStoreService notifications)
        {
            _db = db;
            _hub = hub;
            _presence = presence;
            _notifications = notifications;
        }

        private static bool ValidatePhotoBase64(string? rawBase64, out string normalizedBase64, out string? errorMessage)
        {
            normalizedBase64 = string.Empty;
            if (string.IsNullOrWhiteSpace(rawBase64))
            {
                errorMessage = "Vui lòng chụp hoặc tải ảnh khuôn mặt hợp lệ trước khi xác nhận.";
                return false;
            }

            string cleaned = rawBase64.Trim();
            if (cleaned.Length > MaxBase64PhotoLength)
            {
                errorMessage = "Ảnh khuôn mặt vượt quá dung lượng cho phép.";
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(cleaned);
            }
            catch (FormatException)
            {
                errorMessage = "Dữ liệu ảnh Base64 không hợp lệ.";
                return false;
            }

            if (bytes.Length < 8)
            {
                errorMessage = "Ảnh chấm công không hợp lệ.";
                return false;
            }

            bool isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
            bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
            if (!isJpeg && !isPng)
            {
                errorMessage = "Ảnh chấm công phải là định dạng JPEG hoặc PNG hợp lệ.";
                return false;
            }

            normalizedBase64 = cleaned;
            errorMessage = null;
            return true;
        }

        private static bool ValidatePhotoSource(string? rawSource, out bool isUpload, out string? errorMessage)
        {
            string source = string.IsNullOrWhiteSpace(rawSource) ? "Webcam" : rawSource.Trim();
            if (source.Equals("Webcam", StringComparison.OrdinalIgnoreCase))
            {
                isUpload = false;
                errorMessage = null;
                return true;
            }

            if (source.Equals("Upload", StringComparison.OrdinalIgnoreCase))
            {
                isUpload = true;
                errorMessage = null;
                return true;
            }

            isUpload = false;
            errorMessage = "Nguồn ảnh chấm công không hợp lệ (chỉ hỗ trợ Webcam hoặc Upload).";
            return false;
        }

        private static string? TagUploadAndClampNote(string? note, bool tagUpload)
        {
            string? result = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (tagUpload)
            {
                if (string.IsNullOrEmpty(result))
                {
                    result = UploadPhotoTag;
                }
                else if (!result.Contains(UploadPhotoTag, StringComparison.OrdinalIgnoreCase))
                {
                    result = $"{UploadPhotoTag} | {result}";
                }
            }

            if (result != null && result.Length > 290)
                result = result[..290];

            return result;
        }

        private static bool IsUniqueConstraintViolation(DbUpdateException ex)
        {
            for (Exception? cur = ex.InnerException; cur != null; cur = cur.InnerException)
            {
                if (cur is SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627))
                    return true;
            }
            return false;
        }

        private static ShiftAttendanceDto MapDto(ChamCongCa c, bool includePhotos) => new()
        {
            MaChamCong = c.MaChamCong,
            MaNV = c.MaNV,
            HoTen = c.NhanVien?.HoTen ?? $"NV #{c.MaNV}",
            ChucVu = c.NhanVien?.ChucVu ?? string.Empty,
            RoleID = c.NhanVien?.RoleID ?? 2,
            NgayLam = c.NgayLam,
            TenCa = c.TenCa,
            GioBatDauCa = c.GioBatDauCa,
            GioKetThucCa = c.GioKetThucCa,
            ThoiGianCheckIn = c.ThoiGianCheckIn,
            ThoiGianCheckOut = c.ThoiGianCheckOut,
            TrangThaiCheckIn = c.TrangThaiCheckIn,
            SoPhutTre = c.SoPhutTre,
            TrangThaiCheckOut = c.TrangThaiCheckOut,
            SoPhutLamThucTe = c.SoPhutLamThucTe,
            DonGiaGio = c.DonGiaGio > 0 ? c.DonGiaGio : (c.NhanVien?.LuongTheoGio ?? 0m),
            LuongCa = c.LuongCa,
            TienThuong = c.TienThuong,
            GhiChuQuanLy = c.GhiChuQuanLy,
            HasCheckInPhoto = !string.IsNullOrEmpty(c.AnhCheckIn),
            HasCheckOutPhoto = !string.IsNullOrEmpty(c.AnhCheckOut),
            AnhCheckInBase64 = includePhotos ? c.AnhCheckIn : null,
            AnhCheckOutBase64 = includePhotos ? c.AnhCheckOut : null
        };

        // Lấy trạng thái ca hiện tại của nhân viên đang đăng nhập
        [HttpGet("current")]
        public async Task<IActionResult> GetCurrentShift()
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<StaffCurrentShiftDto>.Fail("Phiên đăng nhập không hợp lệ."));

            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV.Value);
            if (nv == null)
                return NotFound(ApiResponse<StaffCurrentShiftDto>.Fail("Không tìm thấy hồ sơ nhân viên."));

            var openShift = await _db.ChamCongCas
                .Include(c => c.NhanVien)
                .Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var nextMonth = monthStart.AddMonths(1);
            var monthRecords = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.MaNV == maNV.Value && c.NgayLam >= monthStart && c.NgayLam < nextMonth)
                .Select(c => new { c.LuongCa, c.TienThuong })
                .ToListAsync();

            var defaultDef = ShiftSchedules.Resolve(nv.CaLamViec, DateTime.Now);

            var dto = new StaffCurrentShiftDto
            {
                IsInShift = openShift != null,
                ActiveShift = openShift != null ? MapDto(openShift, includePhotos: false) : null,
                DefaultShiftName = defaultDef.Name,
                LuongTheoCa = nv.LuongTheoCa,
                LuongTheoGio = nv.LuongTheoGio,
                ShiftsThisMonth = monthRecords.Count,
                EstimatedSalaryThisMonth = monthRecords.Sum(x => x.LuongCa + x.TienThuong)
            };

            return Ok(ApiResponse<StaffCurrentShiftDto>.Ok(dto));
        }

        // Xác nhận vô ca (Check-in bằng chụp nhận diện khuôn mặt — tính 1 ca lương cố định, thời gian chỉ để quản lý tham khảo sớm/trễ)
        [HttpPost("check-in")]
        public async Task<IActionResult> CheckIn([FromBody] ShiftCheckInRequest req)
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<ShiftAttendanceDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (!ValidatePhotoBase64(req.AnhKhuonMatBase64, out string normalizedPhoto, out string? photoError))
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(photoError!));

            if (!ValidatePhotoSource(req.PhotoSource, out bool isUpload, out string? sourceError))
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(sourceError!));

            NhanVien? lockedNv = null;
            ChamCongCa? savedRecord = null;
            ShiftSchedules.ShiftDefinition? resolvedShift = null;
            string checkInEval = string.Empty;
            DateTime checkInTime = default;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    lockedNv = null;
                    savedRecord = null;
                    resolvedShift = null;
                    checkInEval = string.Empty;
                    checkInTime = default;
                    earlyFail = null;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    try
                    {
                        var nv = await _db.NhanViens
                            .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {maNV.Value}")
                            .FirstOrDefaultAsync();

                        if (nv == null || !nv.TrangThai)
                        {
                            await tx.RollbackAsync();
                            earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Tài khoản nhân viên không hợp lệ hoặc đã bị khóa."));
                            return;
                        }

                        if (isUpload && nv.RoleID != 1)
                        {
                            await tx.RollbackAsync();
                            earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                                "Chỉ Quản lý mới được phép tải ảnh từ máy tính; Thu ngân và Pha chế phải chụp trực tiếp từ webcam."));
                            return;
                        }

                        DateTime now = DateTime.Now;
                        DateTime today = now.Date;

                        ShiftSchedules.ShiftDefinition shiftDef;
                        if (!string.IsNullOrWhiteSpace(req.TenCa))
                        {
                            if (!ShiftSchedules.TryResolveKnownShift(req.TenCa, out shiftDef))
                            {
                                await tx.RollbackAsync();
                                earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Tên ca làm việc không hợp lệ."));
                                return;
                            }
                        }
                        else
                        {
                            shiftDef = ShiftSchedules.Resolve(nv.CaLamViec, now);
                        }

                        if (!ShiftSchedules.TryValidateCheckInWindow(shiftDef, now, out string? windowError))
                        {
                            await tx.RollbackAsync();
                            earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(windowError!));
                            return;
                        }

                        var openShifts = await _db.ChamCongCas
                            .Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null)
                            .ToListAsync();

                        foreach (var stale in openShifts.Where(c => c.NgayLam < today))
                        {
                            var staleDef = ShiftSchedules.Resolve(stale.TenCa, stale.ThoiGianCheckIn);
                            DateTime autoOut = stale.NgayLam.Date.Add(staleDef.EndTime);
                            if (autoOut < stale.ThoiGianCheckIn) autoOut = stale.ThoiGianCheckIn;
                            if (autoOut > now) autoOut = now;
                            decimal staleRate = stale.DonGiaGio > 0 ? stale.DonGiaGio : nv.LuongTheoGio;
                            var (staleMins, stalePay) = ShiftSchedules.CalculateWorkedPayroll(staleDef, stale.NgayLam, stale.ThoiGianCheckIn, autoOut, staleRate);
                            stale.DonGiaGio = staleRate;
                            stale.SoPhutLamThucTe = staleMins;
                            stale.LuongCa = stalePay;
                            stale.ThoiGianCheckOut = autoOut;
                            stale.TrangThaiCheckOut = "Quên check-out (Tự đóng qua ngày)";
                        }

                        if (openShifts.Any(c => c.NgayLam >= today))
                        {
                            await tx.RollbackAsync();
                            earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail(
                                "Bạn đang ở trong một ca làm việc hôm nay chưa check-out. Vui lòng xác nhận tan ca trước khi vào ca mới."));
                            return;
                        }

                        var todayShiftNames = await _db.ChamCongCas
                            .AsNoTracking()
                            .Where(c => c.MaNV == maNV.Value && c.NgayLam == today)
                            .Select(c => c.TenCa)
                            .ToListAsync();

                        if (todayShiftNames.Any(t => string.Equals(t, shiftDef.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            await tx.RollbackAsync();
                            earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail($"Bạn đã xác nhận vô {shiftDef.Name} trong ngày hôm nay rồi."));
                            return;
                        }

                        foreach (string existingName in todayShiftNames)
                        {
                            if (ShiftSchedules.TryResolveKnownShift(existingName, out var existingDef) &&
                                ShiftSchedules.HasTimeOverlap(shiftDef, existingDef))
                            {
                                await tx.RollbackAsync();
                                earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail(
                                    $"{shiftDef.DisplayLabel} bị trùng khung giờ với {existingDef.DisplayLabel} bạn đã chấm công trong ngày hôm nay."));
                                return;
                            }
                        }

                        DateTime scheduledStart = today.Add(shiftDef.StartTime);
                        int lateMinutes = (int)Math.Round((now - scheduledStart).TotalMinutes);

                        string eval = lateMinutes switch
                        {
                            <= -5 => $"Đi sớm {Math.Abs(lateMinutes)} phút",
                            <= 5 => "Đúng giờ",
                            _ => $"Đi trễ {lateMinutes} phút"
                        };

                        string? note = TagUploadAndClampNote(req.GhiChu, nv.RoleID == 1 && isUpload);

                        var record = new ChamCongCa
                        {
                            MaNV = nv.MaNV,
                            NgayLam = today,
                            TenCa = shiftDef.Name,
                            GioBatDauCa = $"{shiftDef.StartTime.Hours:00}:{shiftDef.StartTime.Minutes:00}",
                            GioKetThucCa = $"{shiftDef.EndTime.Hours:00}:{shiftDef.EndTime.Minutes:00}",
                            ThoiGianCheckIn = now,
                            AnhCheckIn = normalizedPhoto,
                            TrangThaiCheckIn = eval,
                            SoPhutTre = lateMinutes,
                            // Lương tính theo thời gian làm thực tế khi check-out
                            SoPhutLamThucTe = 0,
                            DonGiaGio = nv.LuongTheoGio,
                            LuongCa = 0m,
                            TienThuong = 0m,
                            GhiChuQuanLy = note
                        };

                        _db.ChamCongCas.Add(record);
                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();

                        record.NhanVien = nv;
                        lockedNv = nv;
                        savedRecord = record;
                        resolvedShift = shiftDef;
                        checkInEval = eval;
                        checkInTime = now;
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                return Conflict(ApiResponse<ShiftAttendanceDto>.Fail("Bạn đã xác nhận vô ca làm việc này trong ngày hôm nay rồi."));
            }

            if (earlyFail != null)
                return earlyFail;

            bool isOnline = _presence.IsOnline(lockedNv!.MaNV);
            string checkInMsg = $"{lockedNv.HoTen} xác nhận vô {resolvedShift!.Name} lúc {checkInTime:HH:mm} ({checkInEval}).";
            await _notifications.SaveAsync("Admin", "Chấm công ca làm", checkInMsg, "Info", "staff");
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                TrangThai = lockedNv.TrangThai,
                IsOnline = isOnline,
                IsInShift = true,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, isInShift: true),
                EventMessage = checkInMsg,
                Timestamp = checkInTime
            });

            Console.WriteLine($"[SHIFT] NV #{lockedNv.MaNV} ({lockedNv.HoTen}) check-in {resolvedShift.Name} luc {checkInTime:HH:mm} - {checkInEval} - Don gia: {savedRecord!.DonGiaGio:N0}d/h");

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(savedRecord, includePhotos: false),
                $"Đã xác nhận vô {resolvedShift.Name} lúc {checkInTime:HH:mm} ({checkInEval}) • Đơn giá: {savedRecord.DonGiaGio:N0} đ/giờ (chốt lương khi tan ca)."));
        }

        // Xác nhận tan ca (Check-out bằng chụp nhận diện khuôn mặt — không làm thay đổi tiền lương ca)
        [HttpPost("check-out")]
        public async Task<IActionResult> CheckOut([FromBody] ShiftCheckOutRequest req)
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<ShiftAttendanceDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (!ValidatePhotoBase64(req.AnhKhuonMatBase64, out string normalizedPhoto, out string? photoError))
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(photoError!));

            if (!ValidatePhotoSource(req.PhotoSource, out bool isUpload, out string? sourceError))
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(sourceError!));

            NhanVien? lockedNv = null;
            ChamCongCa? savedRecord = null;
            string checkOutEval = string.Empty;
            DateTime checkOutTime = default;
            bool stillInShift = false;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                lockedNv = null;
                savedRecord = null;
                checkOutEval = string.Empty;
                checkOutTime = default;
                stillInShift = false;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                try
                {
                    var nv = await _db.NhanViens
                        .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {maNV.Value}")
                        .FirstOrDefaultAsync();

                    if (nv == null)
                    {
                        await tx.RollbackAsync();
                        earlyFail = NotFound(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy hồ sơ nhân viên."));
                        return;
                    }

                    if (isUpload && nv.RoleID != 1)
                    {
                        await tx.RollbackAsync();
                        earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                            "Chỉ Quản lý mới được phép tải ảnh từ máy tính; Thu ngân và Pha chế phải chụp trực tiếp từ webcam."));
                        return;
                    }

                    var query = _db.ChamCongCas.Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null);
                    var record = req.MaChamCong.HasValue
                        ? await query.FirstOrDefaultAsync(c => c.MaChamCong == req.MaChamCong.Value)
                        : await query.OrderByDescending(c => c.ThoiGianCheckIn).FirstOrDefaultAsync();

                    if (record == null)
                    {
                        await tx.RollbackAsync();
                        earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy ca làm việc đang mở để xác nhận tan ca."));
                        return;
                    }

                    DateTime now = DateTime.Now;
                    if ((now - record.ThoiGianCheckIn).TotalMinutes < 15.0)
                    {
                        await tx.RollbackAsync();
                        earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(
                            "Chưa đủ 15 phút kể từ lúc check-in để tự tan ca. Nếu chấm công nhầm, vui lòng liên hệ Quản lý để hủy ca nhầm."));
                        return;
                    }

                    var shiftDef = ShiftSchedules.Resolve(record.TenCa, record.ThoiGianCheckIn);
                    string eval;
                    if (record.NgayLam.Date < now.Date)
                    {
                        eval = $"Check-out qua ngày ({record.NgayLam:dd/MM})";
                    }
                    else
                    {
                        DateTime scheduledEnd = record.NgayLam.Date.Add(shiftDef.EndTime);
                        int diffEndMins = (int)Math.Round((now - scheduledEnd).TotalMinutes);

                        eval = diffEndMins switch
                        {
                            < -5 => $"Về sớm {Math.Abs(diffEndMins)} phút",
                            <= 10 => "Đúng giờ",
                            _ => $"Ở lại thêm {diffEndMins} phút"
                        };
                    }

                    decimal hourlyRate = record.DonGiaGio > 0 ? record.DonGiaGio : nv.LuongTheoGio;
                    var (workedMinutes, calculatedSalary) = ShiftSchedules.CalculateWorkedPayroll(
                        shiftDef, record.NgayLam, record.ThoiGianCheckIn, now, hourlyRate);

                    record.ThoiGianCheckOut = now;
                    record.TrangThaiCheckOut = eval;
                    record.AnhCheckOut = normalizedPhoto;
                    record.DonGiaGio = hourlyRate;
                    record.SoPhutLamThucTe = workedMinutes;
                    record.LuongCa = calculatedSalary;

                    if (!string.IsNullOrWhiteSpace(req.GhiChu))
                    {
                        string extra = req.GhiChu.Trim();
                        record.GhiChuQuanLy = string.IsNullOrWhiteSpace(record.GhiChuQuanLy)
                            ? extra
                            : $"{record.GhiChuQuanLy} | Tan ca: {extra}";
                    }
                    record.GhiChuQuanLy = TagUploadAndClampNote(record.GhiChuQuanLy, nv.RoleID == 1 && isUpload);

                    await _db.SaveChangesAsync();

                    stillInShift = await _db.ChamCongCas.AsNoTracking()
                        .AnyAsync(c => c.MaNV == record.MaNV && c.ThoiGianCheckOut == null);

                    await tx.CommitAsync();

                    record.NhanVien = nv;
                    lockedNv = nv;
                    savedRecord = record;
                    checkOutEval = eval;
                    checkOutTime = now;
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            bool isOnline = _presence.IsOnline(lockedNv!.MaNV);
            string durText = ShiftSchedules.FormatDuration(savedRecord!.SoPhutLamThucTe);
            string checkOutMsg = $"{lockedNv.HoTen} tan {savedRecord.TenCa} lúc {checkOutTime:HH:mm} ({checkOutEval} • {durText} • {savedRecord.LuongCa:N0} đ).";
            await _notifications.SaveAsync("Admin", "Chấm công ca làm", checkOutMsg, "Info", "staff");
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                TrangThai = lockedNv.TrangThai,
                IsOnline = isOnline,
                IsInShift = stillInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, stillInShift),
                EventMessage = checkOutMsg,
                Timestamp = checkOutTime
            });

            Console.WriteLine($"[SHIFT] NV #{lockedNv.MaNV} check-out {savedRecord.TenCa} luc {checkOutTime:HH:mm} - {checkOutEval} - {durText} - {savedRecord.LuongCa:N0}d");

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(savedRecord, includePhotos: false),
                $"Đã xác nhận tan {savedRecord.TenCa} lúc {checkOutTime:HH:mm} ({checkOutEval}) • Thực làm: {durText} • Lương: {savedRecord.LuongCa:N0} đ."));
        }

        // Quản lý đóng ca hộ cho nhân viên quên check-out
        [HttpPost("{maChamCong}/force-checkout")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> ForceCheckOut(int maChamCong, [FromBody] ForceCheckOutShiftRequest? req = null)
        {
            int? targetMaNV = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.MaChamCong == maChamCong)
                .Select(c => (int?)c.MaNV)
                .FirstOrDefaultAsync();

            if (targetMaNV == null)
                return NotFound(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy bản ghi chấm công."));

            ChamCongCa? savedRecord = null;
            NhanVien? lockedNv = null;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                savedRecord = null;
                lockedNv = null;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                try
                {
                    var nv = await _db.NhanViens
                        .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {targetMaNV.Value}")
                        .FirstOrDefaultAsync();

                    var record = await _db.ChamCongCas
                        .Include(c => c.NhanVien)
                        .FirstOrDefaultAsync(c => c.MaChamCong == maChamCong);

                    if (record == null)
                    {
                        await tx.RollbackAsync();
                        earlyFail = NotFound(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy bản ghi chấm công."));
                        return;
                    }

                    if (record.ThoiGianCheckOut != null)
                    {
                        await tx.RollbackAsync();
                        earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail("Ca làm việc này đã được check-out trước đó."));
                        return;
                    }

                    var shiftDef = ShiftSchedules.Resolve(record.TenCa, record.ThoiGianCheckIn);
                    DateTime scheduledEnd = record.NgayLam.Date.Add(shiftDef.EndTime);
                    DateTime now = DateTime.Now;
                    DateTime suggestedOut = now < scheduledEnd ? now : scheduledEnd;
                    if (suggestedOut < record.ThoiGianCheckIn) suggestedOut = record.ThoiGianCheckIn;

                    DateTime checkOutAt = req?.ThoiGianCheckOut ?? suggestedOut;
                    if (checkOutAt < record.ThoiGianCheckIn)
                    {
                        await tx.RollbackAsync();
                        earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(
                            $"Giờ check-out ({checkOutAt:HH:mm dd/MM}) không được nhỏ hơn giờ check-in ({record.ThoiGianCheckIn:HH:mm dd/MM})."));
                        return;
                    }

                    decimal hourlyRate = record.DonGiaGio > 0 ? record.DonGiaGio : (nv?.LuongTheoGio ?? record.NhanVien?.LuongTheoGio ?? 30000m);
                    var (workedMinutes, calculatedSalary) = ShiftSchedules.CalculateWorkedPayroll(
                        shiftDef, record.NgayLam, record.ThoiGianCheckIn, checkOutAt, hourlyRate);

                    record.ThoiGianCheckOut = checkOutAt;
                    record.TrangThaiCheckOut = "Quản lý đóng ca hộ";
                    record.DonGiaGio = hourlyRate;
                    record.SoPhutLamThucTe = workedMinutes;
                    record.LuongCa = calculatedSalary;

                    if (!string.IsNullOrWhiteSpace(req?.GhiChuQuanLy))
                    {
                        string extra = req.GhiChuQuanLy.Trim();
                        string existing = record.GhiChuQuanLy?.Trim() ?? string.Empty;
                        if (string.IsNullOrEmpty(existing) || extra.StartsWith(existing, StringComparison.OrdinalIgnoreCase))
                        {
                            record.GhiChuQuanLy = extra;
                        }
                        else if (!existing.Contains(extra, StringComparison.OrdinalIgnoreCase))
                        {
                            record.GhiChuQuanLy = $"{existing} | {extra}";
                        }

                        if (record.GhiChuQuanLy != null && record.GhiChuQuanLy.Length > 290)
                            record.GhiChuQuanLy = record.GhiChuQuanLy[..290];
                    }

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();

                    savedRecord = record;
                    lockedNv = nv ?? record.NhanVien;
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            bool stillInShift = await _db.ChamCongCas
                .AsNoTracking()
                .AnyAsync(c => c.MaNV == savedRecord!.MaNV && c.ThoiGianCheckOut == null);

            bool isOnline = _presence.IsOnline(savedRecord!.MaNV);
            bool trangThai = lockedNv?.TrangThai ?? true;
            string hoTen = lockedNv?.HoTen ?? $"NV #{savedRecord.MaNV}";

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = savedRecord.MaNV,
                HoTen = hoTen,
                TrangThai = trangThai,
                IsOnline = isOnline,
                IsInShift = stillInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(trangThai, isOnline, stillInShift),
                EventMessage = $"Quản lý đã đóng ca hộ cho {hoTen} ({savedRecord.TenCa}).",
                Timestamp = DateTime.Now
            });

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(savedRecord, includePhotos: false),
                $"Đã đóng ca hộ cho {hoTen} ({savedRecord.TenCa})."));
        }

        // Quản lý hủy bản ghi chấm công nhầm
        [HttpDelete("{maChamCong}")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> DeleteShift(int maChamCong)
        {
            int? targetMaNV = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.MaChamCong == maChamCong)
                .Select(c => (int?)c.MaNV)
                .FirstOrDefaultAsync();

            if (targetMaNV == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy bản ghi chấm công."));

            int deletedMaNV = 0;
            string hoTen = string.Empty;
            string tenCa = string.Empty;
            bool trangThai = true;
            bool stillInShift = false;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                deletedMaNV = 0;
                hoTen = string.Empty;
                tenCa = string.Empty;
                trangThai = true;
                stillInShift = false;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                try
                {
                    var nv = await _db.NhanViens
                        .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {targetMaNV.Value}")
                        .FirstOrDefaultAsync();

                    var record = await _db.ChamCongCas
                        .Include(c => c.NhanVien)
                        .FirstOrDefaultAsync(c => c.MaChamCong == maChamCong);

                    if (record == null)
                    {
                        await tx.RollbackAsync();
                        earlyFail = NotFound(ApiResponse<bool>.Fail("Không tìm thấy bản ghi chấm công."));
                        return;
                    }

                    deletedMaNV = record.MaNV;
                    hoTen = nv?.HoTen ?? record.NhanVien?.HoTen ?? $"NV #{deletedMaNV}";
                    tenCa = record.TenCa;
                    trangThai = nv?.TrangThai ?? record.NhanVien?.TrangThai ?? true;

                    _db.ChamCongCas.Remove(record);
                    await _db.SaveChangesAsync();

                    stillInShift = await _db.ChamCongCas
                        .AsNoTracking()
                        .AnyAsync(c => c.MaNV == deletedMaNV && c.ThoiGianCheckOut == null);

                    await tx.CommitAsync();
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            bool isOnline = _presence.IsOnline(deletedMaNV);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = deletedMaNV,
                HoTen = hoTen,
                TrangThai = trangThai,
                IsOnline = isOnline,
                IsInShift = stillInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(trangThai, isOnline, stillInShift),
                EventMessage = $"Quản lý đã hủy ca chấm công #{maChamCong} ({tenCa}) của {hoTen}.",
                Timestamp = DateTime.Now
            });

            return Ok(ApiResponse<bool>.Ok(true, $"Đã hủy ca chấm công #{maChamCong} ({tenCa}) của {hoTen}."));
        }

        // Quản lý xem lịch sử chấm công & đánh giá đi sớm/trễ của nhân viên
        [HttpGet("history")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> GetHistory([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? maNV, [FromQuery] int limit = 1000)
        {
            DateTime fromDate = (from ?? DateTime.Today.AddDays(-30)).Date;
            DateTime toDate = (to ?? DateTime.Today).Date;
            if (fromDate > toDate)
                return BadRequest(ApiResponse<List<ShiftAttendanceDto>>.Fail("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc."));

            int effectiveLimit = Math.Clamp(limit, 1, 2000);

            var query = _db.ChamCongCas
                .AsNoTracking()
                .Include(c => c.NhanVien)
                .Where(c => c.NgayLam >= fromDate && c.NgayLam <= toDate);

            if (maNV.HasValue && maNV.Value > 0)
                query = query.Where(c => c.MaNV == maNV.Value);

            var list = await query
                .OrderByDescending(c => c.NgayLam)
                .ThenByDescending(c => c.ThoiGianCheckIn)
                .Take(effectiveLimit)
                .Select(c => new ShiftAttendanceDto
                {
                    MaChamCong = c.MaChamCong,
                    MaNV = c.MaNV,
                    HoTen = c.NhanVien != null ? c.NhanVien.HoTen : $"NV #{c.MaNV}",
                    ChucVu = c.NhanVien != null ? c.NhanVien.ChucVu : string.Empty,
                    RoleID = c.NhanVien != null ? c.NhanVien.RoleID : 2,
                    NgayLam = c.NgayLam,
                    TenCa = c.TenCa,
                    GioBatDauCa = c.GioBatDauCa,
                    GioKetThucCa = c.GioKetThucCa,
                    ThoiGianCheckIn = c.ThoiGianCheckIn,
                    ThoiGianCheckOut = c.ThoiGianCheckOut,
                    TrangThaiCheckIn = c.TrangThaiCheckIn,
                    SoPhutTre = c.SoPhutTre,
                    TrangThaiCheckOut = c.TrangThaiCheckOut,
                    SoPhutLamThucTe = c.SoPhutLamThucTe,
                    DonGiaGio = c.DonGiaGio > 0 ? c.DonGiaGio : (c.NhanVien != null ? c.NhanVien.LuongTheoGio : 0m),
                    LuongCa = c.LuongCa,
                    TienThuong = c.TienThuong,
                    GhiChuQuanLy = c.GhiChuQuanLy,
                    HasCheckInPhoto = c.AnhCheckIn != null && c.AnhCheckIn.Length > 0,
                    HasCheckOutPhoto = c.AnhCheckOut != null && c.AnhCheckOut.Length > 0
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ShiftAttendanceDto>>.Ok(list));
        }

        // Quản lý xem chi tiết ảnh khuôn mặt check-in / check-out của một lượt chấm công
        [HttpGet("{maChamCong}/photos")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> GetShiftPhotos(int maChamCong)
        {
            var record = await _db.ChamCongCas
                .AsNoTracking()
                .Include(c => c.NhanVien)
                .FirstOrDefaultAsync(c => c.MaChamCong == maChamCong);

            if (record == null)
                return NotFound(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy bản ghi chấm công."));

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(MapDto(record, includePhotos: true)));
        }

        // Quản lý cập nhật tiền thưởng (thưởng chuyên cần / đi sớm / cuối tháng) & ghi chú cho ca làm
        [HttpPost("{maChamCong}/bonus")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> UpdateBonus(int maChamCong, [FromBody] UpdateShiftBonusRequest req)
        {
            if (req.TienThuong < 0 || req.TienThuong > 50_000_000m)
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Tiền thưởng phải từ 0 đến 50.000.000 đ."));

            var record = await _db.ChamCongCas.Include(c => c.NhanVien).FirstOrDefaultAsync(c => c.MaChamCong == maChamCong);
            if (record == null)
                return NotFound(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy bản ghi chấm công."));

            record.TienThuong = req.TienThuong;
            record.GhiChuQuanLy = string.IsNullOrWhiteSpace(req.GhiChuQuanLy) ? null : req.GhiChuQuanLy.Trim();
            if (record.GhiChuQuanLy?.Length > 290)
                record.GhiChuQuanLy = record.GhiChuQuanLy[..290];

            await _db.SaveChangesAsync();
            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(record, includePhotos: false),
                $"Đã cập nhật thưởng ({record.TienThuong:N0} đ) cho {record.NhanVien?.HoTen}."));
        }
    }
}
