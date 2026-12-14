using CafeServer.Data;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1")]
    [Route("api/admin/staff")]
    public class AdminStaffController : ControllerBase
    {
        private readonly CafeDbContext _db;

        public AdminStaffController(CafeDbContext db)
        {
            _db = db;
        }

        private static string DefaultChucVuByRole(int roleId) => roleId switch
        {
            1 => "Quản lý",
            2 => "Thu ngân",
            3 => "Pha chế",
            _ => "Nhân viên"
        };

        private static StaffDto ToDto(NhanVien nv) => new()
        {
            MaNV = nv.MaNV,
            HoTen = nv.HoTen,
            SDT = nv.SDT,
            ChucVu = nv.ChucVu,
            RoleID = nv.RoleID,
            Username = nv.Username,
            CaLamViec = nv.CaLamViec,
            TrangThai = nv.TrangThai
        };

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] string? keyword)
        {
            var query = _db.NhanViens.AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(nv => nv.HoTen.Contains(kw) || nv.Username.Contains(kw) || nv.SDT.Contains(kw));
            }

            var list = await query
                .OrderBy(nv => nv.RoleID)
                .ThenBy(nv => nv.MaNV)
                .Select(nv => new StaffDto
                {
                    MaNV = nv.MaNV,
                    HoTen = nv.HoTen,
                    SDT = nv.SDT,
                    ChucVu = nv.ChucVu,
                    RoleID = nv.RoleID,
                    Username = nv.Username,
                    CaLamViec = nv.CaLamViec,
                    TrangThai = nv.TrangThai
                })
                .ToListAsync();

            return Ok(ApiResponse<List<StaffDto>>.Ok(list));
        }

        [HttpPost]
        public async Task<IActionResult> CreateStaff([FromBody] UpsertStaffRequest req)
        {
            string hoTen = req.HoTen?.Trim() ?? string.Empty;
            string sdt = req.SDT?.Trim() ?? string.Empty;
            string username = req.Username?.Trim() ?? string.Empty;
            string password = req.Password ?? string.Empty;

            if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(sdt) || string.IsNullOrWhiteSpace(username))
                return BadRequest(ApiResponse<StaffDto>.Fail("Họ tên, SĐT và Username không được để trống."));

            if (string.IsNullOrWhiteSpace(password) || password.Length < 4)
                return BadRequest(ApiResponse<StaffDto>.Fail("Mật khẩu tài khoản mới phải có ít nhất 4 ký tự."));

            if (req.RoleID is < 1 or > 3)
                return BadRequest(ApiResponse<StaffDto>.Fail("RoleID phải là 1 (Quản lý), 2 (Thu ngân) hoặc 3 (Pha chế)."));

            bool usernameExists = await _db.NhanViens.AnyAsync(nv => nv.Username.ToLower() == username.ToLower());
            if (usernameExists)
                return Conflict(ApiResponse<StaffDto>.Fail($"Tên đăng nhập '{username}' đã tồn tại."));

            bool sdtExists = await _db.NhanViens.AnyAsync(nv => nv.SDT == sdt);
            if (sdtExists)
                return Conflict(ApiResponse<StaffDto>.Fail($"Số điện thoại '{sdt}' đã được sử dụng cho nhân viên khác."));

            var entity = new NhanVien
            {
                HoTen = hoTen,
                SDT = sdt,
                RoleID = req.RoleID,
                ChucVu = string.IsNullOrWhiteSpace(req.ChucVu) ? DefaultChucVuByRole(req.RoleID) : req.ChucVu.Trim(),
                Username = username,
                Password = PasswordHelper.HashSha256(password),
                CaLamViec = string.IsNullOrWhiteSpace(req.CaLamViec) ? null : req.CaLamViec.Trim(),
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

            string hoTen = req.HoTen?.Trim() ?? string.Empty;
            string sdt = req.SDT?.Trim() ?? string.Empty;
            string username = req.Username?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(hoTen) || string.IsNullOrWhiteSpace(sdt) || string.IsNullOrWhiteSpace(username))
                return BadRequest(ApiResponse<StaffDto>.Fail("Họ tên, SĐT và Username không được để trống."));

            if (req.RoleID is < 1 or > 3)
                return BadRequest(ApiResponse<StaffDto>.Fail("RoleID phải là 1 (Quản lý), 2 (Thu ngân) hoặc 3 (Pha chế)."));

            if (currentAdminId.HasValue && maNV == currentAdminId.Value)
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

            entity.HoTen = hoTen;
            entity.SDT = sdt;
            entity.RoleID = req.RoleID;
            entity.ChucVu = string.IsNullOrWhiteSpace(req.ChucVu) ? DefaultChucVuByRole(req.RoleID) : req.ChucVu.Trim();
            entity.Username = username;
            entity.CaLamViec = string.IsNullOrWhiteSpace(req.CaLamViec) ? null : req.CaLamViec.Trim();
            entity.TrangThai = req.TrangThai;

            if (!string.IsNullOrWhiteSpace(req.Password))
            {
                if (req.Password.Length < 4)
                    return BadRequest(ApiResponse<StaffDto>.Fail("Mật khẩu mới phải có ít nhất 4 ký tự."));
                entity.Password = PasswordHelper.HashSha256(req.Password);
            }

            await _db.SaveChangesAsync();
            return Ok(ApiResponse<StaffDto>.Ok(ToDto(entity), $"Đã cập nhật hồ sơ '{entity.HoTen}'."));
        }

        [HttpPost("{maNV}/toggle-status")]
        public async Task<IActionResult> ToggleStatus(int maNV, [FromBody] ToggleStaffStatusRequest req)
        {
            if (maNV == req.CurrentAdminId && !req.TrangThai)
                return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự khóa tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            entity.TrangThai = req.TrangThai;
            await _db.SaveChangesAsync();

            string msg = entity.TrangThai
                ? $"Đã mở khóa tài khoản '{entity.Username}'."
                : $"Đã khóa tài khoản '{entity.Username}'.";

            return Ok(ApiResponse<StaffDto>.Ok(ToDto(entity), msg));
        }

        [HttpPost("{maNV}/role")]
        public async Task<IActionResult> UpdateRole(int maNV, [FromBody] UpdateStaffRoleRequest req)
        {
            if (req.RoleID is < 1 or > 3)
                return BadRequest(ApiResponse<StaffDto>.Fail("RoleID phải là 1, 2 hoặc 3."));

            if (maNV == req.CurrentAdminId && req.RoleID != 1)
                return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự thay đổi quyền của tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            entity.RoleID = req.RoleID;
            entity.ChucVu = string.IsNullOrWhiteSpace(req.ChucVu) ? DefaultChucVuByRole(req.RoleID) : req.ChucVu.Trim();
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<StaffDto>.Ok(ToDto(entity), $"Đã cập nhật phân quyền cho '{entity.HoTen}'."));
        }

        [HttpDelete("{maNV}")]
        public async Task<IActionResult> DeleteStaff(int maNV, [FromQuery] int? currentAdminId)
        {
            if (currentAdminId.HasValue && maNV == currentAdminId.Value)
                return BadRequest(ApiResponse<bool>.Fail("Không thể tự xóa tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy nhân viên."));

            bool hasHistory = await _db.HoaDons.AnyAsync(h => h.MaNV == maNV)
                           || await _db.PhieuKhos.AnyAsync(p => p.MaNV == maNV);
            if (hasHistory)
                return Conflict(ApiResponse<bool>.Fail(
                    $"Nhân viên '{entity.HoTen}' đã có lịch sử xử lý hóa đơn hoặc phiếu kho. Hãy sử dụng chức năng Khóa tài khoản thay vì xóa."));

            _db.NhanViens.Remove(entity);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<bool>.Ok(true, $"Đã xóa nhân viên '{entity.HoTen}'."));
        }
    }
}

