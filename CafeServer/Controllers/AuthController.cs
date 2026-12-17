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
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private const int MaxOtpFailedAttempts = 5;
        private static readonly ConcurrentDictionary<string, int> _otpFailedAttempts = new(StringComparer.OrdinalIgnoreCase);

        private readonly CafeDbContext _db;
        private readonly EmailService _emailService;
        private readonly JwtTokenService _jwt;
        private readonly StaffPresenceRegistry _staffPresence;
        private readonly IHubContext<CafeHub> _hub;

        public AuthController(
            CafeDbContext db,
            EmailService emailService,
            JwtTokenService jwt,
            StaffPresenceRegistry staffPresence,
            IHubContext<CafeHub> hub)
        {
            _db = db;
            _emailService = emailService;
            _jwt = jwt;
            _staffPresence = staffPresence;
            _hub = hub;
        }

        [HttpPost("login")]
        [AllowAnonymous]
        [EnableRateLimiting("AuthStrict")]
        public async Task<IActionResult> Login([FromBody] LoginRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Identifier) || string.IsNullOrWhiteSpace(req.Password))
                return BadRequest(ApiResponse<LoginResponse>.Fail("Vui lòng nhập đầy đủ tài khoản và mật khẩu."));

            string hashed = PasswordHelper.HashSha256(req.Password);
            string id = req.Identifier.Trim();

            // 0. Chế độ đăng nhập thống nhất (Auto): tự động nhận diện Nhân viên / Khách hàng theo tài khoản
            if (string.IsNullOrWhiteSpace(req.DeviceMode) || req.DeviceMode.Equals(DeviceModes.Auto, StringComparison.OrdinalIgnoreCase))
            {
                var staff = await _db.NhanViens
                    .FirstOrDefaultAsync(x => (x.Username == id || x.SDT == id) && x.Password == hashed);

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

                    var (staffToken, staffExp) = _jwt.GenerateToken(staff.MaNV, staff.HoTen, staff.RoleID, mode);
                    return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
                    {
                        UserId = staff.MaNV,
                        FullName = staff.HoTen,
                        RoleId = staff.RoleID,
                        RoleName = roleDisplay,
                        SDT = staff.SDT,
                        SignalRGroup = group,
                        AccessToken = staffToken,
                        TokenExpiresAt = staffExp,
                        CaLamViec = staff.CaLamViec,
                        LuongTheoCa = staff.LuongTheoCa,
                        LuongTheoGio = staff.LuongTheoGio
                    }, $"Chào mừng {staff.HoTen}!"));
                }

                var customer = await _db.KhachHangs
                    .FirstOrDefaultAsync(x => (x.SDT == id || x.Email == id) && x.MatKhau == hashed);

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
                var kh = await _db.KhachHangs
                    .FirstOrDefaultAsync(x => (x.SDT == id || x.Email == id) && x.MatKhau == hashed);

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
                bool isStaff = await _db.NhanViens.AnyAsync(x => (x.Username == id || x.SDT == id) && x.Password == hashed);
                if (isStaff)
                    return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản nhân viên không có quyền truy cập trên thiết bị Khách hàng!"));

                return BadRequest(ApiResponse<LoginResponse>.Fail("Sai số điện thoại/email hoặc mật khẩu!"));
            }

            // 2. Thiết bị nội bộ: Client 2 (Quản lý/Thu ngân) hoặc Client KDS (Pha chế)
            var nv = await _db.NhanViens
                .FirstOrDefaultAsync(x => (x.Username == id || x.SDT == id) && x.Password == hashed);

            if (nv == null)
            {
                bool isCustomer = await _db.KhachHangs.AnyAsync(x => (x.SDT == id || x.Email == id) && x.MatKhau == hashed);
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

                var (token, exp) = _jwt.GenerateToken(nv.MaNV, nv.HoTen, nv.RoleID, DeviceModes.ClientQuanLy);
                return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
                {
                    UserId = nv.MaNV,
                    FullName = nv.HoTen,
                    RoleId = nv.RoleID,
                    RoleName = nv.RoleID == 1 ? "Quản lý" : "Thu ngân",
                    SDT = nv.SDT,
                    SignalRGroup = SignalREvents.GroupQuanLy,
                    AccessToken = token,
                    TokenExpiresAt = exp,
                    CaLamViec = nv.CaLamViec,
                    LuongTheoCa = nv.LuongTheoCa,
                    LuongTheoGio = nv.LuongTheoGio
                }, $"Đăng nhập {nv.ChucVu} thành công!"));
            }

            if (req.DeviceMode == DeviceModes.ClientKDS)
            {
                if (nv.RoleID != 3 && nv.RoleID != 1)
                    return BadRequest(ApiResponse<LoginResponse>.Fail("Tài khoản này không có quyền truy cập màn hình Pha chế (KDS)!"));

                var (token, exp) = _jwt.GenerateToken(nv.MaNV, nv.HoTen, nv.RoleID, DeviceModes.ClientKDS);
                return Ok(ApiResponse<LoginResponse>.Ok(new LoginResponse
                {
                    UserId = nv.MaNV,
                    FullName = nv.HoTen,
                    RoleId = nv.RoleID,
                    RoleName = nv.ChucVu,
                    SDT = nv.SDT,
                    SignalRGroup = SignalREvents.GroupKDS,
                    AccessToken = token,
                    TokenExpiresAt = exp,
                    CaLamViec = nv.CaLamViec,
                    LuongTheoCa = nv.LuongTheoCa,
                    LuongTheoGio = nv.LuongTheoGio
                }, "Đăng nhập màn hình Pha chế (KDS) thành công!"));
            }

            return BadRequest(ApiResponse<LoginResponse>.Fail("Chế độ thiết bị không hợp lệ."));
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
                        bool isInShift = await _db.ChamCongCas.AsNoTracking()
                            .AnyAsync(c => c.MaNV == maNV && c.ThoiGianCheckOut == null);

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
                MatKhau = PasswordHelper.HashSha256(req.MatKhau),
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

            kh.MatKhau = PasswordHelper.HashSha256(req.MatKhauMoi);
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
