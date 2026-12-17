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

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1")]
    [Route("api/admin/staff")]
    public class AdminStaffController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly StaffPresenceRegistry _presence;
        private readonly IHubContext<CafeHub> _hub;

        public AdminStaffController(CafeDbContext db, StaffPresenceRegistry presence, IHubContext<CafeHub> hub)
        {
            _db = db;
            _presence = presence;
            _hub = hub;
        }

        private static string DefaultChucVuByRole(int roleId) => roleId switch
        {
            1 => "Quản lý",
            2 => "Thu ngân",
            3 => "Pha chế",
            _ => "Nhân viên"
        };

        private static decimal DefaultHourlyRateByRole(int roleId) => roleId switch
        {
            1 => 45000m,
            3 => 35000m,
            _ => 30000m
        };

        private static (decimal HourlyRate, decimal ShiftSalary) ResolveSalaryRates(UpsertStaffRequest req, string? caLamViec)
        {
            int stdHours = ShiftSchedules.TryResolveKnownShift(caLamViec, out var def)
                ? ShiftSchedules.GetStandardHours(def)
                : 4;

            if (req.LuongTheoGio > 0)
                return (req.LuongTheoGio, req.LuongTheoGio * stdHours);

            if (req.LuongTheoCa > 0)
                return (Math.Round(req.LuongTheoCa / stdHours, 0, MidpointRounding.AwayFromZero), req.LuongTheoCa);

            decimal fallbackRate = DefaultHourlyRateByRole(req.RoleID);
            return (fallbackRate, fallbackRate * stdHours);
        }

        private StaffDto ToDto(NhanVien nv, ChamCongCa? openShift = null)
        {
            bool isOnline = _presence.IsOnline(nv.MaNV);
            bool isInShift = openShift != null;
            return new StaffDto
            {
                MaNV = nv.MaNV,
                HoTen = nv.HoTen,
                SDT = nv.SDT,
                ChucVu = nv.ChucVu,
                RoleID = nv.RoleID,
                Username = nv.Username,
                CaLamViec = nv.CaLamViec,
                LuongTheoCa = nv.LuongTheoCa,
                LuongTheoGio = nv.LuongTheoGio,
                TrangThai = nv.TrangThai,
                IsOnline = isOnline,
                IsInShift = isInShift,
                CurrentShiftId = openShift?.MaChamCong,
                CurrentShiftName = openShift?.TenCa,
                CurrentCheckInTime = openShift?.ThoiGianCheckIn,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, isOnline, isInShift)
            };
        }

        private static string? ValidateStaffFields(
            UpsertStaffRequest req,
            out string hoTen,
            out string sdt,
            out string username,
            out string chucVu,
            out string? caLamViec)
        {
            hoTen = req.HoTen?.Trim() ?? string.Empty;
            sdt = req.SDT?.Trim() ?? string.Empty;
            username = req.Username?.Trim() ?? string.Empty;
            chucVu = string.IsNullOrWhiteSpace(req.ChucVu) ? DefaultChucVuByRole(req.RoleID) : req.ChucVu.Trim();
            caLamViec = string.IsNullOrWhiteSpace(req.CaLamViec) ? null : req.CaLamViec.Trim();

            if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(sdt) || string.IsNullOrWhiteSpace(username))
                return "Họ tên, SĐT và Username không được để trống.";
            if (hoTen.Length > 100)
                return "Họ tên không được vượt quá 100 ký tự.";
            if (sdt.Length > 15)
                return "Số điện thoại không được vượt quá 15 ký tự.";
            if (username.Length > 50)
                return "Tên đăng nhập không được vượt quá 50 ký tự.";
            if (chucVu.Length > 50)
                return "Chức vụ không được vượt quá 50 ký tự.";
            if (caLamViec?.Length > 50)
                return "Ca làm việc không được vượt quá 50 ký tự.";
            if (req.LuongTheoGio < 0 || req.LuongTheoGio > 5_000_000m)
                return "Lương theo giờ phải nằm trong khoảng từ 0 đến 5.000.000 đ.";
            if (req.LuongTheoCa < 0 || req.LuongTheoCa > 50_000_000m)
                return "Lương theo ca phải nằm trong khoảng từ 0 đến 50.000.000 đ.";
            if (req.RoleID is < 1 or > 3)
                return "RoleID phải là 1 (Quản lý), 2 (Thu ngân) hoặc 3 (Pha chế).";

            return null;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] string? keyword)
        {
            var query = _db.NhanViens.AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(nv => nv.HoTen.Contains(kw) || nv.Username.Contains(kw) || nv.SDT.Contains(kw));
            }

            var entities = await query
                .AsNoTracking()
                .OrderBy(nv => nv.RoleID)
                .ThenBy(nv => nv.MaNV)
                .ToListAsync();

            var openShifts = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.ThoiGianCheckOut == null)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .ToListAsync();

            var openShiftMap = openShifts
                .GroupBy(c => c.MaNV)
                .ToDictionary(g => g.Key, g => g.First());

            var list = entities
                .Select(nv => ToDto(nv, openShiftMap.GetValueOrDefault(nv.MaNV)))
                .ToList();

            return Ok(ApiResponse<List<StaffDto>>.Ok(list));
        }

        [HttpPost]
        public async Task<IActionResult> CreateStaff([FromBody] UpsertStaffRequest req)
        {
            if (ValidateStaffFields(req, out string hoTen, out string sdt, out string username, out string chucVu, out string? caLamViec) is { } validationError)
                return BadRequest(ApiResponse<StaffDto>.Fail(validationError));

            string password = req.Password ?? string.Empty;
            if (string.IsNullOrWhiteSpace(password) || password.Length < 4)
                return BadRequest(ApiResponse<StaffDto>.Fail("Mật khẩu tài khoản mới phải có ít nhất 4 ký tự."));

            bool usernameExists = await _db.NhanViens.AnyAsync(nv => nv.Username.ToLower() == username.ToLower());
            if (usernameExists)
                return Conflict(ApiResponse<StaffDto>.Fail($"Tên đăng nhập '{username}' đã tồn tại."));

            bool sdtExists = await _db.NhanViens.AnyAsync(nv => nv.SDT == sdt);
            if (sdtExists)
                return Conflict(ApiResponse<StaffDto>.Fail($"Số điện thoại '{sdt}' đã được sử dụng cho nhân viên khác."));

            var (hourlyRate, shiftSalary) = ResolveSalaryRates(req, caLamViec);
            var entity = new NhanVien
            {
                HoTen = hoTen,
                SDT = sdt,
                RoleID = req.RoleID,
                ChucVu = chucVu,
                Username = username,
                Password = PasswordHelper.HashSha256(password),
                CaLamViec = caLamViec,
                LuongTheoCa = shiftSalary,
                LuongTheoGio = hourlyRate,
                TrangThai = req.TrangThai
            };

            _db.NhanViens.Add(entity);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<StaffDto>.Ok(ToDto(entity), $"Đã thêm nhân viên '{entity.HoTen}'."));
        }

        [HttpPut("{maNV}")]
        public async Task<IActionResult> UpdateStaff(int maNV, [FromBody] UpsertStaffRequest req, [FromQuery] int? currentAdminId)
        {
            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            if (ValidateStaffFields(req, out string hoTen, out string sdt, out string username, out string chucVu, out string? caLamViec) is { } validationError)
                return BadRequest(ApiResponse<StaffDto>.Fail(validationError));

            int? callerAdminId = CallerClaimsHelper.GetUserId(User) ?? currentAdminId;
            if (callerAdminId.HasValue && maNV == callerAdminId.Value)
            {
                if (!req.TrangThai)
                    return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự khóa tài khoản Quản lý đang đăng nhập!"));
                if (req.RoleID != 1)
                    return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự hạ quyền tài khoản Quản lý đang đăng nhập!"));
            }

            bool duplicate = await _db.NhanViens.AnyAsync(nv => nv.MaNV != maNV && nv.Username.ToLower() == username.ToLower());
            if (duplicate)
                return Conflict(ApiResponse<StaffDto>.Fail($"Tên đăng nhập '{username}' đã tồn tại."));

            bool sdtDuplicate = await _db.NhanViens.AnyAsync(nv => nv.MaNV != maNV && nv.SDT == sdt);
            if (sdtDuplicate)
                return Conflict(ApiResponse<StaffDto>.Fail($"Số điện thoại '{sdt}' đã được sử dụng cho nhân viên khác."));

            bool statusChanged = entity.TrangThai != req.TrangThai;

            var (hourlyRate, shiftSalary) = ResolveSalaryRates(req, caLamViec);
            entity.HoTen = hoTen;
            entity.SDT = sdt;
            entity.RoleID = req.RoleID;
            entity.ChucVu = chucVu;
            entity.Username = username;
            entity.CaLamViec = caLamViec;
            entity.LuongTheoCa = shiftSalary;
            entity.LuongTheoGio = hourlyRate;
            entity.TrangThai = req.TrangThai;

            if (!string.IsNullOrWhiteSpace(req.Password))
            {
                if (req.Password.Length < 4)
                    return BadRequest(ApiResponse<StaffDto>.Fail("Mật khẩu mới phải có ít nhất 4 ký tự."));
                entity.Password = PasswordHelper.HashSha256(req.Password);
            }

            await _db.SaveChangesAsync();

            if (!entity.TrangThai)
                _presence.MarkLoggedOut(entity.MaNV, forceAll: true);

            var openShift = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == entity.MaNV && c.ThoiGianCheckOut == null)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift);
            if (statusChanged || !entity.TrangThai)
            {
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                {
                    MaNV = dto.MaNV,
                    HoTen = dto.HoTen,
                    TrangThai = dto.TrangThai,
                    IsOnline = dto.IsOnline,
                    IsInShift = dto.IsInShift,
                    ActivityStatusText = dto.ActivityStatusText,
                    EventMessage = null,
                    Timestamp = DateTime.Now
                });
            }

            return Ok(ApiResponse<StaffDto>.Ok(dto, $"Đã cập nhật hồ sơ '{entity.HoTen}'."));
        }

        [HttpPost("{maNV}/toggle-status")]
        public async Task<IActionResult> ToggleStatus(int maNV, [FromBody] ToggleStaffStatusRequest req)
        {
            int callerAdminId = CallerClaimsHelper.GetUserId(User) ?? req.CurrentAdminId;
            if (maNV == callerAdminId && !req.TrangThai)
                return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự khóa tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            entity.TrangThai = req.TrangThai;
            await _db.SaveChangesAsync();

            if (!entity.TrangThai)
                _presence.MarkLoggedOut(entity.MaNV, forceAll: true);

            var openShift = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == entity.MaNV && c.ThoiGianCheckOut == null)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = dto.MaNV,
                HoTen = dto.HoTen,
                TrangThai = dto.TrangThai,
                IsOnline = dto.IsOnline,
                IsInShift = dto.IsInShift,
                ActivityStatusText = dto.ActivityStatusText,
                EventMessage = null,
                Timestamp = DateTime.Now
            });

            string msg = entity.TrangThai
                ? $"Đã mở khóa tài khoản '{entity.Username}'."
                : $"Đã khóa tài khoản '{entity.Username}'.";

            return Ok(ApiResponse<StaffDto>.Ok(dto, msg));
        }

        [HttpPost("{maNV}/role")]
        public async Task<IActionResult> UpdateRole(int maNV, [FromBody] UpdateStaffRoleRequest req)
        {
            if (req.RoleID is < 1 or > 3)
                return BadRequest(ApiResponse<StaffDto>.Fail("RoleID phải là 1, 2 hoặc 3."));

            int callerAdminId = CallerClaimsHelper.GetUserId(User) ?? req.CurrentAdminId;
            if (maNV == callerAdminId && req.RoleID != 1)
                return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự thay đổi quyền của tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            string chucVu = string.IsNullOrWhiteSpace(req.ChucVu) ? DefaultChucVuByRole(req.RoleID) : req.ChucVu.Trim();
            if (chucVu.Length > 50)
                return BadRequest(ApiResponse<StaffDto>.Fail("Chức vụ không được vượt quá 50 ký tự."));

            entity.RoleID = req.RoleID;
            entity.ChucVu = chucVu;
            await _db.SaveChangesAsync();

            var openShift = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == entity.MaNV && c.ThoiGianCheckOut == null)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            return Ok(ApiResponse<StaffDto>.Ok(ToDto(entity, openShift), $"Đã cập nhật phân quyền cho '{entity.HoTen}'."));
        }

        [HttpDelete("{maNV}")]
        public async Task<IActionResult> DeleteStaff(int maNV, [FromQuery] int? currentAdminId)
        {
            int? callerAdminId = CallerClaimsHelper.GetUserId(User) ?? currentAdminId;
            if (callerAdminId.HasValue && maNV == callerAdminId.Value)
                return BadRequest(ApiResponse<bool>.Fail("Không thể tự xóa tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy nhân viên."));

            bool hasHistory = await _db.HoaDons.AnyAsync(h => h.MaNV == maNV)
                           || await _db.PhieuKhos.AnyAsync(p => p.MaNV == maNV)
                           || await _db.ChamCongCas.AnyAsync(c => c.MaNV == maNV);
            if (hasHistory)
                return Conflict(ApiResponse<bool>.Fail(
                    $"Nhân viên '{entity.HoTen}' đã có lịch sử xử lý hóa đơn, phiếu kho hoặc chấm công ca. Hãy sử dụng chức năng Khóa tài khoản thay vì xóa."));

            _db.NhanViens.Remove(entity);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<bool>.Ok(true, $"Đã xóa nhân viên '{entity.HoTen}'."));
        }
    }
}

