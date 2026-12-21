using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Data;
using System.Text.RegularExpressions;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private const int MaxOtpFailedAttempts = 5;
        private const int MaxFaceLoginAttempts = 5;
        private static readonly ConcurrentDictionary<string, int> _otpFailedAttempts = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, (int Fails, DateTime ExpiresUtc)> _faceChallengeFails = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, DateTime> _consumedFaceChallenges = new(StringComparer.Ordinal);

        private readonly CafeDbContext _db;
        private readonly EmailService _emailService;
        private readonly JwtTokenService _jwt;
        private readonly StaffPresenceRegistry _staffPresence;
        private readonly IHubContext<CafeHub> _hub;
        private readonly FaceRecognitionService _faceService;
        private readonly NotificationStoreService _notifications;

        public AuthController(
            CafeDbContext db,
            EmailService emailService,
            JwtTokenService jwt,
            StaffPresenceRegistry staffPresence,
            IHubContext<CafeHub> hub,
            FaceRecognitionService faceService,
            NotificationStoreService notifications)
        {
            _db = db;
            _emailService = emailService;
            _jwt = jwt;
            _staffPresence = staffPresence;
            _hub = hub;
            _faceService = faceService;
            _notifications = notifications;
        }

        private static void PruneChallengeCaches()
        {
            if (_consumedFaceChallenges.Count > 500)
            {
                DateTime nowUtc = DateTime.UtcNow;
                foreach (var kv in _consumedFaceChallenges)
                {
                    if (kv.Value <= nowUtc)
                        _consumedFaceChallenges.TryRemove(kv.Key, out _);
                }
            }
            if (_faceChallengeFails.Count > 500)
            {
                DateTime nowUtc = DateTime.UtcNow;
                foreach (var kv in _faceChallengeFails)
                {
                    if (kv.Value.ExpiresUtc <= nowUtc)
                        _faceChallengeFails.TryRemove(kv.Key, out _);
                }
            }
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

        private static ShiftAttendanceDto MapShiftDto(ChamCongCa c, NhanVien nv) => new()
        {
            MaChamCong = c.MaChamCong,
            MaNV = c.MaNV,
            HoTen = nv.HoTen,
            ChucVu = nv.ChucVu,
            RoleID = nv.RoleID,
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
            DonGiaGio = c.DonGiaGio > 0 ? c.DonGiaGio : nv.LuongTheoGio,
            LuongCa = c.LuongCa,
            TienThuong = c.TienThuong,
            GhiChuQuanLy = c.GhiChuQuanLy,
            HasCheckInPhoto = !string.IsNullOrEmpty(c.AnhCheckIn),
            HasCheckOutPhoto = !string.IsNullOrEmpty(c.AnhCheckOut),
            DoTuongDongCheckIn = c.DoTuongDongCheckIn,
            DoTuongDongCheckOut = c.DoTuongDongCheckOut,
            TrangThaiXacThucCheckIn = c.TrangThaiXacThucCheckIn,
            TrangThaiXacThucCheckOut = c.TrangThaiXacThucCheckOut
        };

        private async Task<IActionResult> BuildStaffDirectLoginWithoutFaceAsync(
            NhanVien staff,
            string mode,
            string group,
            string roleDisplay,
            CancellationToken ct)
        {
            DateTime now = DateTime.Now;
            DateTime today = now.Date;
            ChamCongCa? activeShiftRecord = null;
            bool autoCheckedIn = false;
            bool isAlreadyInShift = false;
            string autoCheckInMessage = string.Empty;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    activeShiftRecord = null;
                    autoCheckedIn = false;
                    isAlreadyInShift = false;
                    autoCheckInMessage = string.Empty;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                    try
                    {
                        var openShifts = await _db.ChamCongCas
                            .Where(c => c.MaNV == staff.MaNV && c.ThoiGianCheckOut == null)
                            .ToListAsync(ct);

                        foreach (var stale in openShifts.Where(c => c.NgayLam < today))
                        {
                            var staleDef = ShiftSchedules.Resolve(stale.TenCa, stale.ThoiGianCheckIn);
                            DateTime autoOut = stale.NgayLam.Date.Add(staleDef.EndTime);
                            if (autoOut < stale.ThoiGianCheckIn) autoOut = stale.ThoiGianCheckIn;
                            if (autoOut > now) autoOut = now;
                            decimal staleRate = stale.DonGiaGio > 0 ? stale.DonGiaGio : staff.LuongTheoGio;
                            var (staleMins, stalePay) = ShiftSchedules.CalculateWorkedPayroll(staleDef, stale.NgayLam, stale.ThoiGianCheckIn, autoOut, staleRate);
                            stale.DonGiaGio = staleRate;
                            stale.SoPhutLamThucTe = staleMins;
                            stale.LuongCa = stalePay;
                            stale.ThoiGianCheckOut = autoOut;
                            stale.TrangThaiCheckOut = "Quên check-out (Tự đóng qua ngày)";
                        }

                        var openToday = openShifts
                            .Where(c => c.NgayLam >= today)
                            .OrderByDescending(c => c.ThoiGianCheckIn)
                            .FirstOrDefault();

                        if (openToday != null)
                        {
                            isAlreadyInShift = true;
                            activeShiftRecord = openToday;
                            autoCheckInMessage = $"Đăng nhập thành công (chế độ dự phòng không Face AI). Tiếp tục {openToday.TenCa} (đã vào lúc {openToday.ThoiGianCheckIn:HH:mm}).";
                        }
                        else
                        {
                            var shiftDef = ShiftSchedules.ResolveBestActiveShift(staff.CaLamViec, now);
                            if (!ShiftSchedules.TryValidateCheckInWindow(shiftDef, now, out string? windowErr))
                            {
                                autoCheckInMessage = $"Đăng nhập thành công (chế độ dự phòng không Face AI). Chưa tự động vô {shiftDef.Name}: {windowErr}";
                            }
                            else
                            {
                                var todayShiftNames = await _db.ChamCongCas
                                    .AsNoTracking()
                                    .Where(c => c.MaNV == staff.MaNV && c.NgayLam == today)
                                    .Select(c => c.TenCa)
                                    .ToListAsync(ct);

                                bool duplicateOrOverlap = todayShiftNames.Any(existing =>
                                    string.Equals(existing, shiftDef.Name, StringComparison.OrdinalIgnoreCase) ||
                                    (ShiftSchedules.TryResolveKnownShift(existing, out var existingDef) && ShiftSchedules.HasTimeOverlap(shiftDef, existingDef)));

                                if (duplicateOrOverlap)
                                {
                                    autoCheckInMessage = $"Đăng nhập thành công (chế độ dự phòng). Bạn đã chấm công khung giờ {shiftDef.Name} hôm nay.";
                                }
                                else
                                {
                                    DateTime scheduledStart = today.Add(shiftDef.StartTime);
                                    int lateMinutes = (int)Math.Round((now - scheduledStart).TotalMinutes);
                                    string eval = lateMinutes switch
                                    {
                                        <= -5 => $"Đi sớm {Math.Abs(lateMinutes)} phút",
                                        <= 5 => "Đúng giờ",
                                        _ => $"Đi trễ {lateMinutes} phút"
                                    };

                                    var newRecord = new ChamCongCa
                                    {
                                        MaNV = staff.MaNV,
                                        NgayLam = today,
                                        TenCa = shiftDef.Name,
                                        GioBatDauCa = $"{shiftDef.StartTime.Hours:00}:{shiftDef.StartTime.Minutes:00}",
                                        GioKetThucCa = $"{shiftDef.EndTime.Hours:00}:{shiftDef.EndTime.Minutes:00}",
                                        ThoiGianCheckIn = now,
                                        TrangThaiCheckIn = eval,
                                        SoPhutTre = lateMinutes,
                                        SoPhutLamThucTe = 0,
                                        DonGiaGio = staff.LuongTheoGio,
                                        LuongCa = 0m,
                                        TienThuong = 0m,
                                        GhiChuQuanLy = "Tự động vô ca (chế độ dự phòng tắt Face AI)",
                                        TrangThaiXacThucCheckIn = "Chế độ dự phòng (tắt Face AI)"
                                    };

                                    _db.ChamCongCas.Add(newRecord);
                                    autoCheckedIn = true;
                                    activeShiftRecord = newRecord;
                                    autoCheckInMessage = $"Đăng nhập thành công (chế độ dự phòng không webcam) • Đã tự động vô {shiftDef.Name} lúc {now:HH:mm} ({eval}).";
                                }
                            }
                        }

                        await _db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                    }
                    catch
                    {
                        await tx.RollbackAsync(ct);
                        throw;
                    }
                });
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                autoCheckInMessage = "Đăng nhập thành công (chế độ dự phòng).";
            }

            var (sessionToken, sessionExp) = _jwt.GenerateToken(staff.MaNV, staff.HoTen, staff.RoleID, mode);
            bool hasFace = await _db.NhanVienKhuonMatMaus.AsNoTracking().AnyAsync(m => m.MaNV == staff.MaNV, ct)
                        || await _db.NhanVienKhuonMats.AsNoTracking().AnyAsync(f => f.MaNV == staff.MaNV, ct);

            if (autoCheckedIn && activeShiftRecord != null)
            {
                bool isOnline = _staffPresence.IsOnline(staff.MaNV);
                string checkInMsg = $"{staff.HoTen} đăng nhập & tự động vô {activeShiftRecord.TenCa} lúc {activeShiftRecord.ThoiGianCheckIn:HH:mm} (chế độ dự phòng tắt Face AI).";
                await _notifications.SaveAsync("Admin", "Đăng nhập & Vô ca (Dự phòng)", checkInMsg, "Info", "staff");
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                {
                    MaNV = staff.MaNV,
                    HoTen = staff.HoTen,
                    RoleID = staff.RoleID,
                    ChucVu = staff.ChucVu,
                    TrangThai = staff.TrangThai,
                    IsOnline = isOnline,
                    IsInShift = true,
                    ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(staff.TrangThai, isOnline, isInShift: true),
                    HasRegisteredFace = hasFace,
                    EventMessage = checkInMsg,
                    Timestamp = activeShiftRecord.ThoiGianCheckIn
                }, ct);
            }

            return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
            {
                UserId = staff.MaNV,
                FullName = staff.HoTen,
                RoleId = staff.RoleID,
                RoleName = roleDisplay,
                SDT = staff.SDT,
                SignalRGroup = group,
                AccessToken = sessionToken,
                TokenExpiresAt = sessionExp,
                CaLamViec = staff.CaLamViec,
                LuongTheoCa = staff.LuongTheoCa,
                LuongTheoGio = staff.LuongTheoGio,
                RequiresFaceVerification = false,
                HasRegisteredFace = hasFace,
                AllowPhotoUploadFallback = true,
                IsAlreadyInShift = autoCheckedIn || isAlreadyInShift,
                SuggestedShiftName = activeShiftRecord?.TenCa,
                AutoCheckedIn = autoCheckedIn,
                AutoCheckInMessage = autoCheckInMessage,
                ActiveShift = activeShiftRecord != null ? MapShiftDto(activeShiftRecord, staff) : null
            }, autoCheckInMessage));
        }

        private async Task<IActionResult> BuildStaffFaceChallengeResultAsync(
            NhanVien staff,
            string mode,
            string group,
            string roleDisplay,
            CancellationToken ct)
        {
            // Chế độ dự phòng khi không có webcam hoặc deploy RAM thấp (FaceVerificationSettings:Enabled = false)
            if (!_faceService.IsEnabled)
                return await BuildStaffDirectLoginWithoutFaceAsync(staff, mode, group, roleDisplay, ct);

            bool hasFace = await _db.NhanVienKhuonMatMaus.AsNoTracking().AnyAsync(m => m.MaNV == staff.MaNV, ct)
                        || await _db.NhanVienKhuonMats.AsNoTracking().AnyAsync(f => f.MaNV == staff.MaNV, ct);

            // Nhân viên thường (Thu ngân / Pha chế) bắt buộc phải được Quản lý đăng ký khuôn mặt danh tính trước khi đăng nhập
            if (!hasFace && staff.RoleID != 1)
            {
                return StatusCode(403, ApiResponse<LoginResponse>.Fail(
                    $"Tài khoản nhân viên '{staff.HoTen}' chưa được Quản lý đăng ký khuôn mặt danh tính. " +
                    "Vui lòng nhờ Quản lý quét khuôn mặt trực tiếp hoặc tải ảnh chân dung của bạn trong mục 'Nhân sự & Phân quyền' trước khi đăng nhập!"));
            }

            DateTime today = DateTime.Today;
            var openToday = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.MaNV == staff.MaNV && c.ThoiGianCheckOut == null && c.NgayLam >= today)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync(ct);

            var suggestedShift = ShiftSchedules.ResolveBestActiveShift(staff.CaLamViec, DateTime.Now);
            string? livenessChallenge = _faceService.RequireLiveness ? LivenessChallenges.PickRandom() : null;
            string? livenessInstruction = livenessChallenge != null ? LivenessChallenges.GetInstruction(livenessChallenge) : null;
            var (challengeToken, challengeExp) = _jwt.GenerateFaceChallengeToken(
                staff.MaNV, staff.HoTen, staff.RoleID, mode, livenessChallenge);

            bool isFirstAdminEnroll = !hasFace && staff.RoleID == 1;
            string promptMsg = isFirstAdminEnroll
                ? "Tài khoản Quản lý chưa đăng ký khuôn mặt gốc. Vui lòng quét khuôn mặt (hoặc chọn ảnh chân dung) để khóa danh tính và hoàn tất đăng nhập."
                : "Mật khẩu chính xác! Vui lòng quét khuôn mặt kèm cử động Active Liveness để xác thực danh tính và tự động vào ca làm việc.";

            return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
            {
                UserId = staff.MaNV,
                FullName = staff.HoTen,
                RoleId = staff.RoleID,
                RoleName = roleDisplay,
                SDT = staff.SDT,
                SignalRGroup = group,
                AccessToken = string.Empty,
                TokenExpiresAt = challengeExp,
                CaLamViec = staff.CaLamViec,
                LuongTheoCa = staff.LuongTheoCa,
                LuongTheoGio = staff.LuongTheoGio,
                RequiresFaceVerification = true,
                HasRegisteredFace = hasFace,
                IsFirstTimeAdminEnroll = isFirstAdminEnroll,
                AllowPhotoUploadFallback = staff.RoleID == 1 || _faceService.AllowUploadForAllStaff,
                RequireLivenessForWebcam = _faceService.RequireLiveness,
                LivenessChallenge = livenessChallenge,
                LivenessInstruction = livenessInstruction,
                FaceChallengeToken = challengeToken,
                IsAlreadyInShift = openToday != null,
                SuggestedShiftName = openToday?.TenCa ?? suggestedShift.Name,
                ActiveShift = openToday != null ? MapShiftDto(openToday, staff) : null
            }, promptMsg));
        }

        private async Task<NhanVien?> AuthenticateStaffAsync(string identifier, string rawPassword, CancellationToken ct)
        {
            var candidates = await _db.NhanViens
                .Where(x => x.Username == identifier || x.SDT == identifier)
                .ToListAsync(ct);

            foreach (var candidate in candidates)
            {
                if (PasswordHelper.VerifyPassword(rawPassword, candidate.Password, out bool needsRehash))
                {
                    if (needsRehash)
                    {
                        candidate.Password = PasswordHelper.HashPassword(rawPassword);
                        try { await _db.SaveChangesAsync(ct); }
                        catch { }
                    }
                    return candidate;
                }
            }

            return null;
        }

        private async Task<KhachHang?> AuthenticateCustomerAsync(string identifier, string rawPassword, CancellationToken ct)
        {
            var candidates = await _db.KhachHangs
                .Where(x => x.SDT == identifier || x.Email == identifier)
                .ToListAsync(ct);

            foreach (var candidate in candidates)
            {
                if (PasswordHelper.VerifyPassword(rawPassword, candidate.MatKhau, out bool needsRehash))
                {
                    if (needsRehash)
                    {
                        candidate.MatKhau = PasswordHelper.HashPassword(rawPassword);
                        try { await _db.SaveChangesAsync(ct); }
                        catch { }
                    }
                    return candidate;
                }
            }

            return null;
        }

        [HttpPost("login")]
        [AllowAnonymous]
        [EnableRateLimiting("AuthStrict")]
        public async Task<IActionResult> Login([FromBody] LoginRequest req, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(req.Identifier) || string.IsNullOrWhiteSpace(req.Password))
                return BadRequest(ApiResponse<LoginResponse>.Fail("Vui lòng nhập đầy đủ tài khoản và mật khẩu."));

            string id = req.Identifier.Trim();

            // 0. Chế độ đăng nhập thống nhất (Auto): tự động nhận diện Nhân viên / Khách hàng theo tài khoản
            if (string.IsNullOrWhiteSpace(req.DeviceMode) || req.DeviceMode.Equals(DeviceModes.Auto, StringComparison.OrdinalIgnoreCase))
            {
                var staff = await AuthenticateStaffAsync(id, req.Password, ct);

                if (staff != null)
                {
                    if (!staff.TrangThai)
                        return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản nhân viên này đã bị khóa hoặc ngừng hoạt động."));

                    string mode = staff.RoleID == 3 ? DeviceModes.ClientKDS : DeviceModes.ClientQuanLy;
                    string group = staff.RoleID == 3 ? SignalREvents.GroupKDS : SignalREvents.GroupQuanLy;
                    string roleDisplay = staff.RoleID switch
                    {
                        1 => "Quản lý",
                        2 => "Thu ngân",
                        3 => "Pha chế",
                        _ => staff.ChucVu
                    };

                    return await BuildStaffFaceChallengeResultAsync(staff, mode, group, roleDisplay, ct);
                }

                var customer = await AuthenticateCustomerAsync(id, req.Password, ct);

                if (customer != null)
                {
                    var (custToken, custExp) = _jwt.GenerateToken(customer.MaKH, customer.TenKH, 0, DeviceModes.ClientKhachHang);
                    return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
                    {
                        UserId = customer.MaKH,
                        FullName = customer.TenKH,
                        RoleId = 0,
                        RoleName = "Khách hàng",
                        SDT = customer.SDT,
                        Email = customer.Email,
                        DiemTichLuy = customer.DiemTichLuy,
                        HangThanhVien = customer.HangThanhVien,
                        SignalRGroup = SignalREvents.GroupKhachHang,
                        AccessToken = custToken,
                        TokenExpiresAt = custExp
                    }, $"Chào mừng {customer.TenKH}!"));
                }

                return BadRequest(ApiResponse<LoginResponse>.Fail("Tên đăng nhập / SĐT / Email hoặc mật khẩu không chính xác."));
            }

            // 1. Thiết bị Client 1 - Khách hàng
            if (req.DeviceMode == DeviceModes.ClientKhachHang)
            {
                var kh = await AuthenticateCustomerAsync(id, req.Password, ct);

                if (kh != null)
                {
                    var (token, exp) = _jwt.GenerateToken(kh.MaKH, kh.TenKH, 0, DeviceModes.ClientKhachHang);
                    return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
                    {
                        UserId = kh.MaKH,
                        FullName = kh.TenKH,
                        RoleId = 0,
                        RoleName = "Khách hàng",
                        SDT = kh.SDT,
                        Email = kh.Email,
                        DiemTichLuy = kh.DiemTichLuy,
                        HangThanhVien = kh.HangThanhVien,
                        SignalRGroup = SignalREvents.GroupKhachHang,
                        AccessToken = token,
                        TokenExpiresAt = exp
                    }, "Đăng nhập Khách hàng thành công!"));
                }

                // Kiểm tra ngoại lệ UC02: nhân viên đăng nhập nhầm trên máy khách
                bool isStaff = await AuthenticateStaffAsync(id, req.Password, ct) != null;
                if (isStaff)
                    return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản nhân viên không có quyền truy cập trên thiết bị Khách hàng!"));

                return BadRequest(ApiResponse<LoginResponse>.Fail("Sai số điện thoại/email hoặc mật khẩu!"));
            }

            // 2. Thiết bị nội bộ: Client 2 (Quản lý/Thu ngân) hoặc Client KDS (Pha chế)
            var nv = await AuthenticateStaffAsync(id, req.Password, ct);

            if (nv == null)
            {
                bool isCustomer = await AuthenticateCustomerAsync(id, req.Password, ct) != null;
                if (isCustomer)
                    return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản Khách hàng không có quyền truy cập trên thiết bị nội bộ!"));

                return BadRequest(ApiResponse<LoginResponse>.Fail("Sai tên đăng nhập hoặc mật khẩu!"));
            }

            if (!nv.TrangThai)
                return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản nhân viên này đã bị khóa hoặc ngừng hoạt động."));

            if (req.DeviceMode == DeviceModes.ClientQuanLy)
            {
                if (nv.RoleID != 1 && nv.RoleID != 2)
                    return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản Pha chế không có quyền truy cập máy Quản lý/Thu ngân!"));

                return await BuildStaffFaceChallengeResultAsync(
                    nv,
                    DeviceModes.ClientQuanLy,
                    SignalREvents.GroupQuanLy,
                    nv.RoleID == 1 ? "Quản lý" : "Thu ngân",
                    ct);
            }

            if (req.DeviceMode == DeviceModes.ClientKDS)
            {
                if (nv.RoleID != 3 && nv.RoleID != 1)
                    return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản này không có quyền truy cập màn hình Pha chế (KDS)!"));

                return await BuildStaffFaceChallengeResultAsync(
                    nv,
                    DeviceModes.ClientKDS,
                    SignalREvents.GroupKDS,
                    nv.ChucVu,
                    ct);
            }

            return BadRequest(ApiResponse<LoginResponse>.Fail("Chế độ thiết bị không hợp lệ."));
        }

        /// <summary>
        /// Bước 2 đăng nhập Nhân viên: Xác thực danh tính khuôn mặt AI (Dual-View TTA + đa mẫu),
        /// cấp JWT phiên làm việc và tự động check-in mở ca làm việc.
        /// </summary>
        [HttpPost("verify-face-login")]
        [AllowAnonymous]
        [EnableRateLimiting("AuthStrict")]
        public async Task<IActionResult> VerifyFaceLogin([FromBody] FaceLoginVerifyRequest req, CancellationToken ct)
        {
            PruneChallengeCaches();

            var challenge = _jwt.ValidateFaceChallengeToken(req.FaceChallengeToken);
            if (challenge == null)
                return Unauthorized(ApiResponse<LoginResponse>.Fail("Phiên xác thực khuôn mặt đã hết hạn (5 phút) hoặc không hợp lệ. Vui lòng đăng nhập lại."));

            if (_consumedFaceChallenges.ContainsKey(challenge.ChallengeId))
                return Unauthorized(ApiResponse<LoginResponse>.Fail("Phiên xác thực khuôn mặt này đã được sử dụng. Vui lòng đăng nhập lại."));

            if (_faceChallengeFails.TryGetValue(challenge.ChallengeId, out var failState) && failState.Fails >= MaxFaceLoginAttempts)
                return StatusCode(429, ApiResponse<LoginResponse>.Fail("Bạn đã xác thực khuôn mặt sai quá 5 lần. Vui lòng đăng nhập lại từ đầu."));

            if (!FaceRecognitionService.ValidatePhotoSource(req.PhotoSource, out bool isUpload, out string? sourceError))
                return BadRequest(ApiResponse<LoginResponse>.Fail(sourceError!));

            if (isUpload && challenge.RoleId != 1 && !_faceService.AllowUploadForAllStaff)
            {
                return StatusCode(403, ApiResponse<LoginResponse>.Fail(
                    "Chỉ Quản lý mới được phép tải ảnh từ máy tính; Thu ngân và Pha chế bắt buộc quét khuôn mặt trực tiếp qua webcam."));
            }

            // Trích xuất khuôn mặt AI (Dual-View TTA + Active Liveness cho Webcam) TRƯỚC khi mở transaction SQL
            string normalizedPhoto;
            FaceExtractionResult extraction;
            bool livenessVerified = false;

            if (!isUpload && _faceService.RequireLiveness)
            {
                if (!FaceRecognitionService.ValidateLivenessFrameSet(
                        req.AnhKhuonMatBase64,
                        req.LivenessFramesBase64,
                        out normalizedPhoto,
                        out var frameBytesList,
                        out string? livenessFrameErr))
                {
                    return BadRequest(ApiResponse<LoginResponse>.Fail(livenessFrameErr!));
                }

                string expectedChallenge = LivenessChallenges.IsValid(challenge.LivenessChallenge)
                    ? LivenessChallenges.Normalize(challenge.LivenessChallenge)
                    : LivenessChallenges.Normalize(req.LivenessChallenge);

                var livenessResult = await _faceService.VerifyActiveLivenessAndExtractAsync(frameBytesList, expectedChallenge, ct);
                if (!livenessResult.Success || livenessResult.PrimaryExtraction == null)
                {
                    var updated = _faceChallengeFails.AddOrUpdate(
                        challenge.ChallengeId,
                        _ => (1, DateTime.UtcNow.AddMinutes(6)),
                        (_, old) => (old.Fails + 1, DateTime.UtcNow.AddMinutes(6)));

                    int remain = Math.Max(0, MaxFaceLoginAttempts - updated.Fails);
                    string remainNote = remain > 0
                        ? $" (Còn {remain} lần thử)"
                        : " (Đã hết 5 lần thử — vui lòng đăng nhập lại)";

                    return StatusCode(403, ApiResponse<LoginResponse>.Fail($"{livenessResult.ErrorMessage}{remainNote}"));
                }

                extraction = livenessResult.PrimaryExtraction;
                livenessVerified = true;
            }
            else
            {
                if (!FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out normalizedPhoto, out byte[] photoBytes, out string? photoError))
                    return BadRequest(ApiResponse<LoginResponse>.Fail(photoError!));

                extraction = await _faceService.ExtractSingleFaceAsync(photoBytes, isUploadPhoto: isUpload, ct);
            }

            if (!extraction.Success || extraction.Embedding == null || extraction.EmbeddingBytes == null)
                return BadRequest(ApiResponse<LoginResponse>.Fail(extraction.ErrorMessage!));

            NhanVien? lockedNv = null;
            ChamCongCa? activeShiftRecord = null;
            bool autoCheckedIn = false;
            bool isAlreadyInShift = false;
            bool enrolledAdminBootstrap = false;
            double verifiedScore = 0.0;
            int verifiedPercent = 0;
            int registeredFaceCount = 1;
            string autoCheckInMessage = string.Empty;
            string? mismatchAlertMessage = null;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    lockedNv = null;
                    activeShiftRecord = null;
                    autoCheckedIn = false;
                    isAlreadyInShift = false;
                    enrolledAdminBootstrap = false;
                    verifiedScore = 0.0;
                    verifiedPercent = 0;
                    registeredFaceCount = 1;
                    autoCheckInMessage = string.Empty;
                    mismatchAlertMessage = null;
                    earlyFail = null;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                    try
                    {
                        var nv = await _db.NhanViens
                            .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {challenge.UserId}")
                            .FirstOrDefaultAsync(ct);

                        if (nv == null || !nv.TrangThai || nv.RoleID != challenge.RoleId)
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = Unauthorized(ApiResponse<LoginResponse>.Fail("Tài khoản nhân viên đã bị khóa hoặc thay đổi quyền. Vui lòng đăng nhập lại."));
                            return;
                        }

                        var rawSamples = await _db.NhanVienKhuonMatMaus
                            .AsNoTracking()
                            .Where(m => m.MaNV == nv.MaNV)
                            .Select(m => m.FaceEmbedding)
                            .ToListAsync(ct);

                        var summaryFace = await _db.NhanVienKhuonMats
                            .AsNoTracking()
                            .Where(f => f.MaNV == nv.MaNV)
                            .Select(f => new { f.FaceEmbedding, f.SoAnhMau })
                            .FirstOrDefaultAsync(ct);

                        var sampleVectors = rawSamples
                            .Select(FaceRecognitionService.DeserializeEmbedding)
                            .Where(v => v != null)
                            .Cast<float[]>()
                            .ToList();

                        float[]? centroidVec = FaceRecognitionService.DeserializeEmbedding(summaryFace?.FaceEmbedding);
                        DateTime now = DateTime.Now;
                        DateTime today = now.Date;

                        if (sampleVectors.Count > 0 || centroidVec != null)
                        {
                            var match = FaceRecognitionService.EvaluateProfileMatch(extraction.Embedding, sampleVectors, centroidVec);
                            int pct = FaceRecognitionService.ToSimilarityPercent(match.FinalScore);
                            int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.MatchThreshold);

                            if (match.FinalScore < _faceService.MatchThreshold)
                            {
                                var updated = _faceChallengeFails.AddOrUpdate(
                                    challenge.ChallengeId,
                                    _ => (1, DateTime.UtcNow.AddMinutes(6)),
                                    (_, old) => (old.Fails + 1, DateTime.UtcNow.AddMinutes(6)));

                                int remain = Math.Max(0, MaxFaceLoginAttempts - updated.Fails);
                                await tx.RollbackAsync(ct);
                                Console.WriteLine($"[FACE-LOGIN-REJECT] NV #{nv.MaNV} ({nv.HoTen}) final={match.FinalScore:F3} (max={match.MaxSampleScore:F3}, cen={match.CentroidScore:F3}) < {_faceService.MatchThreshold:F2}");

                                mismatchAlertMessage = $"Cảnh báo bảo mật: Tài khoản {nv.HoTen} ({nv.Username}) xác thực khuôn mặt đăng nhập thất bại (độ tương đồng {pct}%).";
                                string retryHint = remain > 0
                                    ? $"Còn {remain} lần thử — hãy nhìn thẳng camera ở nơi đủ ánh sáng."
                                    : "Đã hết 5 lần thử — vui lòng đăng nhập lại từ đầu.";

                                earlyFail = StatusCode(403, ApiResponse<LoginResponse>.Fail(
                                    $"Xác thực khuôn mặt đăng nhập thất bại! Khuôn mặt chụp không khớp với hồ sơ '{nv.HoTen}' (độ tương đồng: {pct}%, yêu cầu tối thiểu: {reqPct}%). {retryHint}"));
                                return;
                            }

                            verifiedScore = Math.Round(match.FinalScore, 4);
                            verifiedPercent = pct;
                            registeredFaceCount = Math.Max(1, sampleVectors.Count > 0 ? sampleVectors.Count : (summaryFace?.SoAnhMau ?? 1));
                        }
                        else
                        {
                            // Chưa có khuôn mặt gốc: chỉ cho phép Quản lý (Role 1) khởi tạo lần đầu để tránh khóa hệ thống
                            if (nv.RoleID != 1)
                            {
                                await tx.RollbackAsync(ct);
                                earlyFail = StatusCode(403, ApiResponse<LoginResponse>.Fail(
                                    $"Tài khoản '{nv.HoTen}' chưa được Quản lý đăng ký khuôn mặt danh tính. Vui lòng liên hệ Quản lý trước khi đăng nhập."));
                                return;
                            }

                            var allSummaries = await _db.NhanVienKhuonMats
                                .FromSqlRaw(@"
                                    SELECT [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhKhuonMatMau], [ModelVersion], [SoAnhMau], [NgayDangKy], [NguoiDangKyMaNV]
                                    FROM [dbo].[NHANVIEN_KHUONMAT] WITH (UPDLOCK, HOLDLOCK)")
                                .AsNoTracking()
                                .ToListAsync(ct);

                            var allSamplesOther = await _db.NhanVienKhuonMatMaus
                                .FromSqlRaw(@"
                                    SELECT [MaMau], [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhMau], [NguonAnh], [GhiChuGoc], [DoTinCay], [ModelVersion], [NgayTao], [NguoiTaoMaNV]
                                    FROM [dbo].[NHANVIEN_KHUONMAT_MAU] WITH (UPDLOCK, HOLDLOCK)")
                                .AsNoTracking()
                                .ToListAsync(ct);

                            var otherVectors = allSummaries.Where(f => f.MaNV != nv.MaNV).Select(f => (f.MaNV, f.FaceEmbedding))
                                .Concat(allSamplesOther.Where(m => m.MaNV != nv.MaNV).Select(m => (m.MaNV, m.FaceEmbedding)));

                            var dup = _faceService.FindDuplicateStaffFace(extraction.Embedding, otherVectors);
                            if (dup.HasValue)
                            {
                                var otherStaff = await _db.NhanViens.AsNoTracking()
                                    .Where(x => x.MaNV == dup.Value.MaNV)
                                    .Select(x => new { x.HoTen, x.Username })
                                    .FirstOrDefaultAsync(ct);
                                string otherLabel = otherStaff != null ? $"{otherStaff.HoTen} ({otherStaff.Username})" : $"NV #{dup.Value.MaNV}";
                                int dupPct = FaceRecognitionService.ToSimilarityPercent(dup.Value.Similarity);
                                await tx.RollbackAsync(ct);
                                earlyFail = Conflict(ApiResponse<LoginResponse>.Fail(
                                    $"Khuôn mặt này đã được đăng ký cho tài khoản khác ({otherLabel}, độ tương đồng {dupPct}%). Mỗi khuôn mặt chỉ gắn với duy nhất 1 tài khoản!"));
                                return;
                            }

                            string portraitPhoto = extraction.CroppedPortraitBase64 ?? normalizedPhoto;
                            _db.NhanVienKhuonMats.Add(new NhanVienKhuonMat
                            {
                                MaNV = nv.MaNV,
                                FaceEmbedding = extraction.EmbeddingBytes,
                                AnhKhuonMatMau = portraitPhoto,
                                ModelVersion = FaceRecognitionService.CurrentModelVersion,
                                SoAnhMau = 1,
                                NgayDangKy = now,
                                NguoiDangKyMaNV = nv.MaNV
                            });
                            _db.NhanVienKhuonMatMaus.Add(new NhanVienKhuonMatMau
                            {
                                MaNV = nv.MaNV,
                                FaceEmbedding = extraction.EmbeddingBytes,
                                AnhMau = portraitPhoto,
                                NguonAnh = isUpload ? "Upload" : "Webcam",
                                GhiChuGoc = "Đăng ký gốc lần đầu",
                                DoTinCay = Math.Round(extraction.DetectionConfidence, 4),
                                ModelVersion = FaceRecognitionService.CurrentModelVersion,
                                NgayTao = now,
                                NguoiTaoMaNV = nv.MaNV
                            });

                            enrolledAdminBootstrap = true;
                            verifiedScore = 1.0;
                            verifiedPercent = 100;
                            registeredFaceCount = 1;
                        }

                        // === TỰ ĐỘNG MỞ CA LÀM VIỆC NGAY KHI XÁC THỰC ĐĂNG NHẬP THÀNH CÔNG ===
                        var openShifts = await _db.ChamCongCas
                            .Where(c => c.MaNV == nv.MaNV && c.ThoiGianCheckOut == null)
                            .ToListAsync(ct);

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

                        var openToday = openShifts
                            .Where(c => c.NgayLam >= today)
                            .OrderByDescending(c => c.ThoiGianCheckIn)
                            .FirstOrDefault();

                        if (openToday != null)
                        {
                            isAlreadyInShift = true;
                            activeShiftRecord = openToday;
                            autoCheckInMessage = $"Xác thực khuôn mặt thành công ({verifiedPercent}%). Tiếp tục {openToday.TenCa} (đã vào lúc {openToday.ThoiGianCheckIn:HH:mm}).";
                        }
                        else
                        {
                            ShiftSchedules.ShiftDefinition shiftDef = !string.IsNullOrWhiteSpace(req.TenCa) && ShiftSchedules.TryResolveKnownShift(req.TenCa, out var chosenDef)
                                ? chosenDef
                                : ShiftSchedules.ResolveBestActiveShift(nv.CaLamViec, now);

                            if (!ShiftSchedules.TryValidateCheckInWindow(shiftDef, now, out string? windowErr))
                            {
                                autoCheckInMessage = $"Xác thực khuôn mặt thành công ({verifiedPercent}%). Chưa tự động vô {shiftDef.Name}: {windowErr}";
                            }
                            else
                            {
                                var todayShiftNames = await _db.ChamCongCas
                                    .AsNoTracking()
                                    .Where(c => c.MaNV == nv.MaNV && c.NgayLam == today)
                                    .Select(c => c.TenCa)
                                    .ToListAsync(ct);

                                bool duplicateOrOverlap = todayShiftNames.Any(existing =>
                                    string.Equals(existing, shiftDef.Name, StringComparison.OrdinalIgnoreCase) ||
                                    (ShiftSchedules.TryResolveKnownShift(existing, out var existingDef) && ShiftSchedules.HasTimeOverlap(shiftDef, existingDef)));

                                if (duplicateOrOverlap)
                                {
                                    autoCheckInMessage = $"Xác thực khuôn mặt thành công ({verifiedPercent}%). Bạn đã chấm công khung giờ của {shiftDef.Name} trong ngày hôm nay.";
                                }
                                else
                                {
                                    DateTime scheduledStart = today.Add(shiftDef.StartTime);
                                    int lateMinutes = (int)Math.Round((now - scheduledStart).TotalMinutes);
                                    string eval = lateMinutes switch
                                    {
                                        <= -5 => $"Đi sớm {Math.Abs(lateMinutes)} phút",
                                        <= 5 => "Đúng giờ",
                                        _ => $"Đi trễ {lateMinutes} phút"
                                    };

                                    string checkInNote = isUpload
                                        ? "[Ảnh tải lên] | Tự động vô ca khi đăng nhập"
                                        : "Tự động vô ca khi đăng nhập";

                                    var newRecord = new ChamCongCa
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
                                        SoPhutLamThucTe = 0,
                                        DonGiaGio = nv.LuongTheoGio,
                                        LuongCa = 0m,
                                        TienThuong = 0m,
                                        GhiChuQuanLy = checkInNote,
                                        DoTuongDongCheckIn = verifiedScore,
                                        TrangThaiXacThucCheckIn = enrolledAdminBootstrap
                                            ? (livenessVerified ? "Đăng ký gốc & Liveness OK" : "Đăng ký gốc & Đăng nhập AI")
                                            : (livenessVerified ? $"Đăng nhập AI ({verifiedPercent}%) • Liveness OK" : $"Đăng nhập AI ({verifiedPercent}%)")
                                    };

                                    _db.ChamCongCas.Add(newRecord);
                                    autoCheckedIn = true;
                                    activeShiftRecord = newRecord;
                                    autoCheckInMessage = enrolledAdminBootstrap
                                        ? $"Đã đăng ký khuôn mặt gốc & tự động vô {shiftDef.Name} lúc {now:HH:mm} ({eval})."
                                        : $"Xác thực khuôn mặt thành công ({verifiedPercent}%) • Đã tự động vô {shiftDef.Name} lúc {now:HH:mm} ({eval}).";
                                }
                            }
                        }

                        await _db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);
                        lockedNv = nv;
                    }
                    catch
                    {
                        await tx.RollbackAsync(ct);
                        throw;
                    }
                });
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                return Conflict(ApiResponse<LoginResponse>.Fail("Xung đột chấm công ca đồng thời. Vui lòng thử lại."));
            }

            if (earlyFail != null)
            {
                if (!string.IsNullOrWhiteSpace(mismatchAlertMessage))
                {
                    try { await _notifications.SaveAsync("Admin", "Cảnh báo xác thực đăng nhập", mismatchAlertMessage, "Warning", "staff"); }
                    catch { }
                }
                return earlyFail;
            }

            // Đánh dấu Challenge Token đã sử dụng (chống replay)
            _consumedFaceChallenges[challenge.ChallengeId] = DateTime.UtcNow.AddMinutes(6);
            _faceChallengeFails.TryRemove(challenge.ChallengeId, out _);

            string group = challenge.DeviceMode == DeviceModes.ClientKDS ? SignalREvents.GroupKDS : SignalREvents.GroupQuanLy;
            string roleDisplay = lockedNv!.RoleID switch
            {
                1 => "Quản lý",
                2 => "Thu ngân",
                3 => "Pha chế",
                _ => lockedNv.ChucVu
            };

            var (sessionToken, sessionExp) = _jwt.GenerateToken(lockedNv.MaNV, lockedNv.HoTen, lockedNv.RoleID, challenge.DeviceMode);

            bool isOnline = _staffPresence.IsOnline(lockedNv.MaNV);
            bool inShiftNow = autoCheckedIn || isAlreadyInShift;
            if (autoCheckedIn && activeShiftRecord != null)
            {
                string checkInMsg = $"{lockedNv.HoTen} xác thực khuôn mặt ({verifiedPercent}%) đăng nhập & tự động vô {activeShiftRecord.TenCa} lúc {activeShiftRecord.ThoiGianCheckIn:HH:mm} ({activeShiftRecord.TrangThaiCheckIn}).";
                await _notifications.SaveAsync("Admin", "Đăng nhập & Vô ca AI", checkInMsg, "Info", "staff");
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                {
                    MaNV = lockedNv.MaNV,
                    HoTen = lockedNv.HoTen,
                    TrangThai = lockedNv.TrangThai,
                    IsOnline = isOnline,
                    IsInShift = true,
                    ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, isInShift: true),
                    HasRegisteredFace = true,
                    RegisteredFaceCount = registeredFaceCount,
                    EventMessage = checkInMsg,
                    Timestamp = activeShiftRecord.ThoiGianCheckIn
                }, ct);
            }
            else if (enrolledAdminBootstrap)
            {
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                {
                    MaNV = lockedNv.MaNV,
                    HoTen = lockedNv.HoTen,
                    TrangThai = lockedNv.TrangThai,
                    IsOnline = isOnline,
                    IsInShift = inShiftNow,
                    ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, inShiftNow),
                    HasRegisteredFace = true,
                    RegisteredFaceCount = registeredFaceCount,
                    EventMessage = null,
                    Timestamp = DateTime.Now
                }, ct);
            }

            Console.WriteLine($"[FACE-LOGIN] NV #{lockedNv.MaNV} ({lockedNv.HoTen}) OK ({verifiedPercent}%) - AutoCheckIn={autoCheckedIn} - Shift={activeShiftRecord?.TenCa ?? "-"}");

            return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
            {
                UserId = lockedNv.MaNV,
                FullName = lockedNv.HoTen,
                RoleId = lockedNv.RoleID,
                RoleName = roleDisplay,
                SDT = lockedNv.SDT,
                SignalRGroup = group,
                AccessToken = sessionToken,
                TokenExpiresAt = sessionExp,
                CaLamViec = lockedNv.CaLamViec,
                LuongTheoCa = lockedNv.LuongTheoCa,
                LuongTheoGio = lockedNv.LuongTheoGio,
                RequiresFaceVerification = false,
                HasRegisteredFace = true,
                IsAlreadyInShift = inShiftNow,
                SuggestedShiftName = activeShiftRecord?.TenCa,
                AutoCheckedIn = autoCheckedIn,
                AutoCheckInMessage = autoCheckInMessage,
                FaceSimilarityScore = verifiedScore,
                LivenessVerified = livenessVerified,
                ActiveShift = activeShiftRecord != null ? MapShiftDto(activeShiftRecord, lockedNv) : null
            }, autoCheckInMessage));
        }

        [HttpPost("logout")]
        [Authorize]
        public async Task<IActionResult> Logout([FromBody] LogoutRequest? req = null)
        {
            if (CallerClaimsHelper.IsStaff(User) && CallerClaimsHelper.GetUserId(User) is int maNV)
            {
                bool becameOffline = _staffPresence.MarkLoggedOut(maNV, req?.ConnectionId);
                bool stillOnline = _staffPresence.IsOnline(maNV);

                if (becameOffline || !stillOnline)
                {
                    var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV);
                    if (nv != null)
                    {
                        DateTime today = DateTime.Today;
                        bool isInShift = await _db.ChamCongCas.AsNoTracking()
                            .AnyAsync(c => c.MaNV == maNV && c.ThoiGianCheckOut == null && c.NgayLam >= today);

                        await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                        {
                            MaNV = nv.MaNV,
                            HoTen = nv.HoTen,
                            TrangThai = nv.TrangThai,
                            IsOnline = stillOnline,
                            IsInShift = isInShift,
                            ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, stillOnline, isInShift),
                            EventMessage = null,
                            Timestamp = DateTime.Now
                        });
                    }
                }
            }

            return Ok(ApiResponse<string>.Ok("OK", "Đã đăng xuất."));
        }

        [HttpPost("send-otp")]
        [AllowAnonymous]
        [EnableRateLimiting("AuthStrict")]
        public async Task<IActionResult> SendOtp([FromBody] SendOtpRequest req)
        {
            string email = req.Email.Trim();
            if (!Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
                return BadRequest(ApiResponse<string>.Fail("Định dạng Email không hợp lệ."));

            if (req.LoaiOTP == "DangKy")
            {
                if (await _db.KhachHangs.AnyAsync(x => x.Email == email))
                    return BadRequest(ApiResponse<string>.Fail("Email này đã được đăng ký!"));

                if (!string.IsNullOrWhiteSpace(req.SDT) && await _db.KhachHangs.AnyAsync(x => x.SDT == req.SDT.Trim()))
                    return BadRequest(ApiResponse<string>.Fail("Số điện thoại này đã được đăng ký!"));
            }
            else if (req.LoaiOTP == "QuenMatKhau")
            {
                if (!await _db.KhachHangs.AnyAsync(x => x.Email == email))
                    return BadRequest(ApiResponse<string>.Fail("Không tìm thấy tài khoản gắn với Email này!"));
            }
            else
            {
                return BadRequest(ApiResponse<string>.Fail("Loại OTP không hợp lệ."));
            }

            // Sinh mã OTP 6 chữ số, chỉ lưu DB khi gửi email thành công để tránh rác OTP khi lỗi 500
            string otp = Random.Shared.Next(100000, 999999).ToString();

            var (success, message) = await _emailService.SendOtpEmailAsync(email, otp, req.LoaiOTP);
            if (!success)
                return StatusCode(500, ApiResponse<string>.Fail(message));

            var oldOtps = await _db.OtpXacThucs
                .Where(x => x.Email == email && x.LoaiOTP == req.LoaiOTP && !x.DaSuDung)
                .ToListAsync();
            foreach (var old in oldOtps)
                old.DaSuDung = true;

            _db.OtpXacThucs.Add(new OtpXacThuc
            {
                Email = email,
                MaOTP = otp,
                LoaiOTP = req.LoaiOTP,
                ThoiGianHetHan = DateTime.Now.AddMinutes(2),
                DaSuDung = false
            });
            await _db.SaveChangesAsync();
            _otpFailedAttempts.TryRemove(OtpAttemptKey(email, req.LoaiOTP), out _);

            return Ok(ApiResponse<string>.Ok("SENT", message));
        }

        [HttpPost("register")]
        [AllowAnonymous]
        [EnableRateLimiting("AuthStrict")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.TenKH) || string.IsNullOrWhiteSpace(req.SDT) ||
                string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.MatKhau))
                return BadRequest(ApiResponse<string>.Fail("Vui lòng nhập đầy đủ thông tin đăng ký."));

            if (req.MatKhau.Length < 6)
                return BadRequest(ApiResponse<string>.Fail("Mật khẩu phải có ít nhất 6 ký tự."));

            string email = req.Email.Trim();
            string sdt = req.SDT.Trim();
            string tenKH = req.TenKH.Trim();
            if (tenKH.Length > 100 || sdt.Length > 15 || email.Length > 100)
                return BadRequest(ApiResponse<string>.Fail("Họ tên (<=100), SĐT (<=15) hoặc Email (<=100) vượt quá độ dài cho phép."));

            if (await _db.KhachHangs.AnyAsync(x => x.Email == email || x.SDT == sdt))
                return BadRequest(ApiResponse<string>.Fail("Email hoặc SĐT đã tồn tại trong hệ thống."));

            var otpError = await VerifyAndConsumeOtpAsync(email, "DangKy", req.MaOTP);
            if (otpError != null)
                return BadRequest(ApiResponse<string>.Fail(otpError));

            var newCustomer = new KhachHang
            {
                TenKH = req.TenKH.Trim(),
                SDT = sdt,
                Email = email,
                MatKhau = PasswordHelper.HashPassword(req.MatKhau),
                DiemTichLuy = 0,
                HangThanhVien = "Thành viên"
            };

            _db.KhachHangs.Add(newCustomer);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<string>.Ok("OK", "Đăng ký tài khoản thành công! Bạn có thể đăng nhập ngay bây giờ."));
        }

        [HttpPost("reset-password")]
        [AllowAnonymous]
        [EnableRateLimiting("AuthStrict")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.MaOTP) || string.IsNullOrWhiteSpace(req.MatKhauMoi))
                return BadRequest(ApiResponse<string>.Fail("Vui lòng nhập đầy đủ Email, OTP và Mật khẩu mới."));

            if (req.MatKhauMoi.Length < 6)
                return BadRequest(ApiResponse<string>.Fail("Mật khẩu mới phải có ít nhất 6 ký tự."));

            string email = req.Email.Trim();
            var kh = await _db.KhachHangs.FirstOrDefaultAsync(x => x.Email == email);
            if (kh == null)
                return BadRequest(ApiResponse<string>.Fail("Không tìm thấy tài khoản với Email này."));

            var otpError = await VerifyAndConsumeOtpAsync(email, "QuenMatKhau", req.MaOTP);
            if (otpError != null)
                return BadRequest(ApiResponse<string>.Fail(otpError));

            kh.MatKhau = PasswordHelper.HashPassword(req.MatKhauMoi);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<string>.Ok("OK", "Đổi mật khẩu thành công! Vui lòng đăng nhập lại."));
        }

        private static string OtpAttemptKey(string email, string loaiOtp)
            => $"{loaiOtp}:{email.Trim().ToLowerInvariant()}";

        private async Task<string?> VerifyAndConsumeOtpAsync(string email, string loaiOtp, string? inputOtp)
        {
            string code = (inputOtp ?? string.Empty).Trim();
            var otpRecord = await _db.OtpXacThucs
                .Where(x => x.Email == email && x.LoaiOTP == loaiOtp && !x.DaSuDung)
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync();

            if (otpRecord == null || otpRecord.ThoiGianHetHan < DateTime.Now)
                return "Mã OTP không đúng hoặc đã hết hạn (2 phút).";

            string key = OtpAttemptKey(email, loaiOtp);
            if (string.IsNullOrWhiteSpace(code) || otpRecord.MaOTP != code)
            {
                int fails = _otpFailedAttempts.AddOrUpdate(key, 1, (_, c) => c + 1);
                if (fails >= MaxOtpFailedAttempts)
                {
                    otpRecord.DaSuDung = true;
                    await _db.SaveChangesAsync();
                    _otpFailedAttempts.TryRemove(key, out _);
                    return "Bạn đã nhập sai mã OTP quá 5 lần. Vui lòng yêu cầu gửi lại mã OTP mới.";
                }
                return $"Mã OTP không đúng (còn {MaxOtpFailedAttempts - fails} lần thử).";
            }

            otpRecord.DaSuDung = true;
            _otpFailedAttempts.TryRemove(key, out _);
            return null;
        }
    }
}
