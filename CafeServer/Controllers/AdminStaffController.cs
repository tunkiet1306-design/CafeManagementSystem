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
using System.Data;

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
        private readonly FaceRecognitionService _faceService;

        public AdminStaffController(
            CafeDbContext db,
            StaffPresenceRegistry presence,
            IHubContext<CafeHub> hub,
            FaceRecognitionService faceService)
        {
            _db = db;
            _presence = presence;
            _hub = hub;
            _faceService = faceService;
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

        private StaffDto ToDto(NhanVien nv, ChamCongCa? openShift = null, DateTime? faceRegisteredAt = null, int registeredFaceCount = 0)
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
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, isOnline, isInShift),
                HasRegisteredFace = faceRegisteredAt.HasValue || registeredFaceCount > 0,
                FaceRegisteredAt = faceRegisteredAt,
                RegisteredFaceCount = registeredFaceCount > 0 ? registeredFaceCount : (faceRegisteredAt.HasValue ? 1 : 0)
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

            DateTime today = DateTime.Today;
            var openShifts = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.ThoiGianCheckOut == null && c.NgayLam >= today)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .ToListAsync();

            var openShiftMap = openShifts
                .GroupBy(c => c.MaNV)
                .ToDictionary(g => g.Key, g => g.First());

            var faceMap = await _db.NhanVienKhuonMats
                .AsNoTracking()
                .Select(f => new { f.MaNV, f.NgayDangKy, f.SoAnhMau })
                .ToDictionaryAsync(f => f.MaNV, f => (NgayDangKy: (DateTime?)f.NgayDangKy, Count: Math.Max(1, f.SoAnhMau)));

            var list = entities
                .Select(nv =>
                {
                    var hasInfo = faceMap.TryGetValue(nv.MaNV, out var faceInfo);
                    return ToDto(nv, openShiftMap.GetValueOrDefault(nv.MaNV), hasInfo ? faceInfo.NgayDangKy : null, hasInfo ? faceInfo.Count : 0);
                })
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
                Password = PasswordHelper.HashPassword(password),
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

            int? callerAdminId = CallerClaimsHelper.GetUserId(User);
            if (!callerAdminId.HasValue)
                return Unauthorized(ApiResponse<StaffDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (maNV == callerAdminId.Value)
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
            bool roleChanged = entity.RoleID != req.RoleID;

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
                entity.Password = PasswordHelper.HashPassword(req.Password);
            }

            await _db.SaveChangesAsync();

            if (!entity.TrangThai)
            {
                await RevokeStaffSessionsAsync(entity, "Tài khoản của bạn đã bị Quản lý khóa hoặc ngừng hoạt động.", isLocked: true, newRoleId: entity.RoleID);
            }
            else if (roleChanged)
            {
                await RevokeStaffSessionsAsync(entity, $"Quyền truy cập của bạn đã được đổi sang '{entity.ChucVu}'. Vui lòng đăng nhập lại để áp dụng quyền mới.", isLocked: false, newRoleId: entity.RoleID);
            }

            DateTime today = DateTime.Today;
            var openShift = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == entity.MaNV && c.ThoiGianCheckOut == null && c.NgayLam >= today)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            var faceInfo = await _db.NhanVienKhuonMats.AsNoTracking()
                .Where(f => f.MaNV == entity.MaNV)
                .Select(f => new { f.NgayDangKy, f.SoAnhMau })
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift, faceInfo?.NgayDangKy, faceInfo != null ? Math.Max(1, faceInfo.SoAnhMau) : 0);
            if (statusChanged || roleChanged || !entity.TrangThai)
            {
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
                {
                    MaNV = dto.MaNV,
                    HoTen = dto.HoTen,
                    RoleID = dto.RoleID,
                    ChucVu = dto.ChucVu,
                    TrangThai = dto.TrangThai,
                    IsOnline = dto.IsOnline,
                    IsInShift = dto.IsInShift,
                    ActivityStatusText = dto.ActivityStatusText,
                    HasRegisteredFace = dto.HasRegisteredFace,
                    RegisteredFaceCount = dto.RegisteredFaceCount,
                    EventMessage = null,
                    Timestamp = DateTime.Now
                });
            }

            return Ok(ApiResponse<StaffDto>.Ok(dto, $"Đã cập nhật hồ sơ '{entity.HoTen}'."));
        }

        [HttpPost("{maNV}/toggle-status")]
        public async Task<IActionResult> ToggleStatus(int maNV, [FromBody] ToggleStaffStatusRequest req)
        {
            int? callerAdminId = CallerClaimsHelper.GetUserId(User);
            if (!callerAdminId.HasValue)
                return Unauthorized(ApiResponse<StaffDto>.Fail("Phiên đăng nhập không hợp lệ."));
            if (maNV == callerAdminId.Value && !req.TrangThai)
                return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự khóa tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            entity.TrangThai = req.TrangThai;
            await _db.SaveChangesAsync();

            if (!entity.TrangThai)
            {
                await RevokeStaffSessionsAsync(entity, "Tài khoản của bạn đã bị Quản lý khóa.", isLocked: true, newRoleId: entity.RoleID);
            }

            DateTime today = DateTime.Today;
            var openShift = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == entity.MaNV && c.ThoiGianCheckOut == null && c.NgayLam >= today)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            var faceInfo = await _db.NhanVienKhuonMats.AsNoTracking()
                .Where(f => f.MaNV == entity.MaNV)
                .Select(f => new { f.NgayDangKy, f.SoAnhMau })
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift, faceInfo?.NgayDangKy, faceInfo != null ? Math.Max(1, faceInfo.SoAnhMau) : 0);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = dto.MaNV,
                HoTen = dto.HoTen,
                RoleID = dto.RoleID,
                ChucVu = dto.ChucVu,
                TrangThai = dto.TrangThai,
                IsOnline = dto.IsOnline,
                IsInShift = dto.IsInShift,
                ActivityStatusText = dto.ActivityStatusText,
                HasRegisteredFace = dto.HasRegisteredFace,
                RegisteredFaceCount = dto.RegisteredFaceCount,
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

            int? callerAdminId = CallerClaimsHelper.GetUserId(User);
            if (!callerAdminId.HasValue)
                return Unauthorized(ApiResponse<StaffDto>.Fail("Phiên đăng nhập không hợp lệ."));
            if (maNV == callerAdminId.Value && req.RoleID != 1)
                return BadRequest(ApiResponse<StaffDto>.Fail("Không thể tự thay đổi quyền của tài khoản Quản lý đang đăng nhập!"));

            var entity = await _db.NhanViens.FindAsync(maNV);
            if (entity == null)
                return NotFound(ApiResponse<StaffDto>.Fail("Không tìm thấy nhân viên."));

            string chucVu = string.IsNullOrWhiteSpace(req.ChucVu) ? DefaultChucVuByRole(req.RoleID) : req.ChucVu.Trim();
            if (chucVu.Length > 50)
                return BadRequest(ApiResponse<StaffDto>.Fail("Chức vụ không được vượt quá 50 ký tự."));

            bool roleChanged = entity.RoleID != req.RoleID;
            entity.RoleID = req.RoleID;
            entity.ChucVu = chucVu;
            await _db.SaveChangesAsync();

            if (roleChanged)
            {
                await RevokeStaffSessionsAsync(entity, $"Quyền truy cập của bạn đã được Quản lý đổi sang '{entity.ChucVu}'. Vui lòng đăng nhập lại.", isLocked: false, newRoleId: entity.RoleID);
            }

            DateTime today = DateTime.Today;
            var openShift = await _db.ChamCongCas.AsNoTracking()
                .Where(c => c.MaNV == entity.MaNV && c.ThoiGianCheckOut == null && c.NgayLam >= today)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .FirstOrDefaultAsync();

            var faceInfo = await _db.NhanVienKhuonMats.AsNoTracking()
                .Where(f => f.MaNV == entity.MaNV)
                .Select(f => new { f.NgayDangKy, f.SoAnhMau })
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift, faceInfo?.NgayDangKy, faceInfo != null ? Math.Max(1, faceInfo.SoAnhMau) : 0);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = dto.MaNV,
                HoTen = dto.HoTen,
                RoleID = dto.RoleID,
                ChucVu = dto.ChucVu,
                TrangThai = dto.TrangThai,
                IsOnline = dto.IsOnline,
                IsInShift = dto.IsInShift,
                ActivityStatusText = dto.ActivityStatusText,
                HasRegisteredFace = dto.HasRegisteredFace,
                RegisteredFaceCount = dto.RegisteredFaceCount,
                EventMessage = $"Quản lý đã cập nhật phân quyền của {dto.HoTen} thành '{dto.ChucVu}'.",
                Timestamp = DateTime.Now
            });

            return Ok(ApiResponse<StaffDto>.Ok(dto, $"Đã cập nhật phân quyền cho '{entity.HoTen}'."));
        }

        private async Task RevokeStaffSessionsAsync(NhanVien entity, string reason, bool isLocked, int? newRoleId)
        {
            var connectionIds = _presence.RevokeAllConnections(entity.MaNV);
            if (connectionIds.Count == 0)
                return;

            var evt = new SessionRevokedEvent
            {
                MaNV = entity.MaNV,
                Reason = reason,
                IsLocked = isLocked,
                NewRoleId = newRoleId,
                Timestamp = DateTime.Now
            };

            foreach (string cid in connectionIds)
            {
                try { await _hub.Groups.RemoveFromGroupAsync(cid, SignalREvents.GroupQuanLy); } catch { }
                try { await _hub.Groups.RemoveFromGroupAsync(cid, SignalREvents.GroupKDS); } catch { }
                try { await _hub.Clients.Client(cid).SendAsync(SignalREvents.ForceLogout, evt); } catch { }
            }

            // Cho client một khoảng ngắn để nhận thông báo ForceLogout rồi ngắt cưỡng bức kết nối ở phía server
            _ = Task.Run(async () =>
            {
                await Task.Delay(350);
                CafeHub.AbortConnections(connectionIds);
            });
        }

        private async Task<StaffFaceProfileDto> BuildFaceProfileDtoAsync(NhanVien nv, CancellationToken ct)
        {
            var summary = await _db.NhanVienKhuonMats.AsNoTracking().FirstOrDefaultAsync(f => f.MaNV == nv.MaNV, ct);
            var samples = await _db.NhanVienKhuonMatMaus.AsNoTracking()
                .Where(m => m.MaNV == nv.MaNV)
                .OrderBy(m => m.NgayTao)
                .ThenBy(m => m.MaMau)
                .ToListAsync(ct);

            var sampleDtos = samples.Select(m => new StaffFaceSampleDto
            {
                MaMau = m.MaMau,
                NguonAnh = m.NguonAnh,
                GhiChuGoc = m.GhiChuGoc,
                DoTinCay = m.DoTinCay,
                NgayTao = m.NgayTao,
                AnhMauBase64 = m.AnhMau
            }).ToList();

            return new StaffFaceProfileDto
            {
                MaNV = nv.MaNV,
                HoTen = nv.HoTen,
                HasRegisteredFace = summary != null || sampleDtos.Count > 0,
                NgayDangKy = summary?.NgayDangKy ?? sampleDtos.FirstOrDefault()?.NgayTao,
                ModelVersion = summary?.ModelVersion ?? sampleDtos.LastOrDefault()?.NguonAnh,
                AnhKhuonMatMauBase64 = summary?.AnhKhuonMatMau ?? sampleDtos.FirstOrDefault()?.AnhMauBase64,
                SampleCount = sampleDtos.Count > 0 ? sampleDtos.Count : (summary != null ? Math.Max(1, summary.SoAnhMau) : 0),
                MaxSamples = FaceRecognitionService.MaxSamplesPerStaff,
                Samples = sampleDtos
            };
        }

        // Quản lý xem hồ sơ khuôn mặt danh tính (gồm tất cả ảnh mẫu đa góc) của nhân viên
        [HttpGet("{maNV}/face")]
        public async Task<IActionResult> GetStaffFace(int maNV, CancellationToken ct)
        {
            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV, ct);
            if (nv == null)
                return NotFound(ApiResponse<StaffFaceProfileDto>.Fail("Không tìm thấy nhân viên."));

            var dto = await BuildFaceProfileDtoAsync(nv, ct);
            return Ok(ApiResponse<StaffFaceProfileDto>.Ok(dto));
        }

        // Quản lý đăng ký / bổ sung 1 mẫu khuôn mặt cho nhân viên
        [HttpPost("{maNV}/face")]
        public async Task<IActionResult> RegisterStaffFace(int maNV, [FromBody] RegisterFaceRequest req, CancellationToken ct)
        {
            return await EnrollStaffFacesInternalAsync(maNV, new List<RegisterFaceRequest> { req }, req.ReplaceExisting, ct);
        }

        // Quản lý đăng ký / bổ sung hàng loạt 1-5 góc khuôn mặt (quét webcam trực tiếp hoặc tải nhiều ảnh từ máy)
        [HttpPost("{maNV}/face/batch")]
        public async Task<IActionResult> RegisterStaffFaceBatch(int maNV, [FromBody] BatchRegisterFaceRequest req, CancellationToken ct)
        {
            if (req.Samples == null || req.Samples.Count == 0)
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail("Vui lòng chụp hoặc chọn ít nhất 1 ảnh khuôn mặt."));

            return await EnrollStaffFacesInternalAsync(maNV, req.Samples, req.ReplaceExisting, ct);
        }

        private sealed record PreparedFaceSample(
            float[] Embedding,
            byte[] EmbeddingBytes,
            string PortraitBase64,
            string PhotoSource,
            string GhiChuGoc,
            float Confidence);

        private async Task<IActionResult> EnrollStaffFacesInternalAsync(
            int maNV,
            List<RegisterFaceRequest> requests,
            bool replaceExisting,
            CancellationToken ct)
        {
            if (requests.Count == 0)
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail("Vui lòng chụp hoặc chọn ít nhất 1 ảnh khuôn mặt."));

            if (requests.Count > FaceRecognitionService.MaxSamplesPerStaff)
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(
                    $"Mỗi nhân viên chỉ được đăng ký tối đa {FaceRecognitionService.MaxSamplesPerStaff} ảnh mẫu khuôn mặt."));

            // Bước 1: Kiểm tra ảnh & trích xuất đặc trưng AI (Dual-View TTA) NGOÀI transaction SQL
            var prepared = new List<PreparedFaceSample>(requests.Count);
            for (int i = 0; i < requests.Count; i++)
            {
                var item = requests[i];
                string prefix = requests.Count > 1 ? $"Ảnh thứ {i + 1}: " : string.Empty;

                if (!FaceRecognitionService.ValidatePhotoBase64(item.AnhKhuonMatBase64, out string normalizedPhoto, out byte[] photoBytes, out string? photoError))
                    return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail($"{prefix}{photoError}"));

                if (!FaceRecognitionService.ValidatePhotoSource(item.PhotoSource, out bool isUpload, out string? sourceError))
                    return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail($"{prefix}{sourceError}"));

                var extraction = await _faceService.ExtractSingleFaceAsync(photoBytes, isUploadPhoto: isUpload, ct);
                if (!extraction.Success || extraction.Embedding == null || extraction.EmbeddingBytes == null)
                    return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail($"{prefix}{extraction.ErrorMessage}"));

                string note = string.IsNullOrWhiteSpace(item.GhiChuGoc)
                    ? (isUpload ? $"Ảnh tải lên #{i + 1}" : $"Webcam góc #{i + 1}")
                    : item.GhiChuGoc.Trim();
                if (note.Length > 75) note = note[..75];

                prepared.Add(new PreparedFaceSample(
                    extraction.Embedding,
                    extraction.EmbeddingBytes,
                    extraction.CroppedPortraitBase64 ?? normalizedPhoto,
                    isUpload ? "Upload" : "Webcam",
                    note,
                    extraction.DetectionConfidence));
            }

            // Bước 2: Kiểm tra nội bộ tất cả ảnh trong batch phải là CÙNG 1 NGƯỜI DUY NHẤT!
            if (prepared.Count > 1)
            {
                int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.SamePersonEnrollThreshold);
                for (int i = 0; i < prepared.Count; i++)
                {
                    for (int j = i + 1; j < prepared.Count; j++)
                    {
                        float sim = FaceRecognitionService.ComputeCosineSimilarity(prepared[i].Embedding, prepared[j].Embedding);
                        if (sim < _faceService.SamePersonEnrollThreshold)
                        {
                            int pct = FaceRecognitionService.ToSimilarityPercent(sim);
                            return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(
                                $"Ảnh thứ {j + 1} không khớp cùng một người với ảnh thứ {i + 1} (độ tương đồng {pct}% < yêu cầu {reqPct}%). " +
                                "Một tài khoản chỉ được phép đăng ký các góc chụp của DUY NHẤT 1 nhân viên!"));
                        }
                    }
                }
            }

            int? callerAdminId = CallerClaimsHelper.GetUserId(User);
            NhanVien? lockedNv = null;
            DateTime registeredAt = default;
            bool isInShift = false;
            int finalSampleCount = 0;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                lockedNv = null;
                registeredAt = default;
                isInShift = false;
                finalSampleCount = 0;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                try
                {
                    var nv = await _db.NhanViens
                        .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {maNV}")
                        .FirstOrDefaultAsync(ct);

                    if (nv == null)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = NotFound(ApiResponse<StaffFaceProfileDto>.Fail("Không tìm thấy nhân viên."));
                        return;
                    }

                    // Khóa đồng thời bảng tổng hợp và bảng mẫu để chống trùng khuôn mặt giữa 2 tài khoản
                    var allSummaries = await _db.NhanVienKhuonMats
                        .FromSqlRaw(@"
                            SELECT [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhKhuonMatMau], [ModelVersion], [SoAnhMau], [NgayDangKy], [NguoiDangKyMaNV]
                            FROM [dbo].[NHANVIEN_KHUONMAT] WITH (UPDLOCK, HOLDLOCK)")
                        .AsNoTracking()
                        .ToListAsync(ct);

                    var allSampleRows = await _db.NhanVienKhuonMatMaus
                        .FromSqlRaw(@"
                            SELECT [MaMau], [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhMau], [NguonAnh], [GhiChuGoc], [DoTinCay], [ModelVersion], [NgayTao], [NguoiTaoMaNV]
                            FROM [dbo].[NHANVIEN_KHUONMAT_MAU] WITH (UPDLOCK, HOLDLOCK)")
                        .AsNoTracking()
                        .ToListAsync(ct);

                    var otherVectors = allSummaries.Where(f => f.MaNV != maNV).Select(f => (f.MaNV, f.FaceEmbedding))
                        .Concat(allSampleRows.Where(m => m.MaNV != maNV).Select(m => (m.MaNV, m.FaceEmbedding)))
                        .ToList();

                    // Kiểm tra chống trùng khuôn mặt với mọi tài khoản nhân viên khác
                    for (int i = 0; i < prepared.Count; i++)
                    {
                        var dup = _faceService.FindDuplicateStaffFace(prepared[i].Embedding, otherVectors);
                        if (dup.HasValue)
                        {
                            var otherStaff = await _db.NhanViens.AsNoTracking()
                                .Where(x => x.MaNV == dup.Value.MaNV)
                                .Select(x => new { x.HoTen, x.Username })
                                .FirstOrDefaultAsync(ct);
                            string otherLabel = otherStaff != null ? $"{otherStaff.HoTen} ({otherStaff.Username})" : $"NV #{dup.Value.MaNV}";
                            int dupPct = FaceRecognitionService.ToSimilarityPercent(dup.Value.Similarity);
                            string prefix = prepared.Count > 1 ? $"Ảnh thứ {i + 1}: " : string.Empty;

                            await tx.RollbackAsync(ct);
                            Console.WriteLine($"[FACE-DUP] Admin enroll NV #{maNV} trùng mặt với NV #{dup.Value.MaNV} ({dupPct}%)");
                            earlyFail = Conflict(ApiResponse<StaffFaceProfileDto>.Fail(
                                $"{prefix}Khuôn mặt này đã được đăng ký cho tài khoản nhân viên khác ({otherLabel}, độ tương đồng {dupPct}%). Mỗi khuôn mặt chỉ được gắn với duy nhất 1 tài khoản!"));
                            return;
                        }
                    }

                    var existingOwnSamples = await _db.NhanVienKhuonMatMaus
                        .Where(m => m.MaNV == maNV)
                        .OrderBy(m => m.NgayTao)
                        .ToListAsync(ct);

                    var existingSummary = await _db.NhanVienKhuonMats.FirstOrDefaultAsync(f => f.MaNV == maNV, ct);

                    if (!replaceExisting && (existingOwnSamples.Count > 0 || existingSummary != null))
                    {
                        int currentCount = existingOwnSamples.Count;
                        if (currentCount + prepared.Count > FaceRecognitionService.MaxSamplesPerStaff)
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(
                                $"Tài khoản '{nv.HoTen}' hiện đã có {currentCount}/{FaceRecognitionService.MaxSamplesPerStaff} ảnh mẫu. " +
                                $"Hãy chọn 'Thay thế toàn bộ hồ sơ mặt' hoặc xóa bớt ảnh cũ trước khi thêm {prepared.Count} ảnh mới."));
                            return;
                        }

                        var existingVecs = existingOwnSamples
                            .Select(m => FaceRecognitionService.DeserializeEmbedding(m.FaceEmbedding))
                            .Where(v => v != null)
                            .Cast<float[]>()
                            .ToList();
                        float[]? existingCentroid = FaceRecognitionService.DeserializeEmbedding(existingSummary?.FaceEmbedding);

                        int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.SamePersonEnrollThreshold);
                        for (int i = 0; i < prepared.Count; i++)
                        {
                            var match = FaceRecognitionService.EvaluateProfileMatch(prepared[i].Embedding, existingVecs, existingCentroid);
                            if (match.FinalScore < _faceService.SamePersonEnrollThreshold)
                            {
                                int pct = FaceRecognitionService.ToSimilarityPercent(match.FinalScore);
                                string prefix = prepared.Count > 1 ? $"Ảnh thứ {i + 1}: " : string.Empty;
                                await tx.RollbackAsync(ct);
                                earlyFail = BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(
                                    $"{prefix}Khuôn mặt bổ sung không khớp với khuôn mặt gốc đã đăng ký của '{nv.HoTen}' (độ tương đồng {pct}% < yêu cầu {reqPct}%). " +
                                    "Một tài khoản chỉ được chứa ảnh của 1 người duy nhất — nếu cần đổi hẳn khuôn mặt gốc hãy tích chọn 'Thay thế toàn bộ'."));
                                return;
                            }
                        }
                    }
                    else if (replaceExisting && existingOwnSamples.Count > 0)
                    {
                        _db.NhanVienKhuonMatMaus.RemoveRange(existingOwnSamples);
                        existingOwnSamples.Clear();
                    }

                    DateTime now = DateTime.Now;
                    foreach (var p in prepared)
                    {
                        var entitySample = new NhanVienKhuonMatMau
                        {
                            MaNV = maNV,
                            FaceEmbedding = p.EmbeddingBytes,
                            AnhMau = p.PortraitBase64,
                            NguonAnh = p.PhotoSource,
                            GhiChuGoc = p.GhiChuGoc,
                            DoTinCay = Math.Round(p.Confidence, 4),
                            ModelVersion = FaceRecognitionService.CurrentModelVersion,
                            NgayTao = now,
                            NguoiTaoMaNV = callerAdminId
                        };
                        _db.NhanVienKhuonMatMaus.Add(entitySample);
                        existingOwnSamples.Add(entitySample);
                    }

                    var allFinalVecs = existingOwnSamples
                        .Select(m => FaceRecognitionService.DeserializeEmbedding(m.FaceEmbedding))
                        .Where(v => v != null)
                        .Cast<float[]>()
                        .ToList();

                    float[] centroid = FaceRecognitionService.ComputePrototypeCentroid(allFinalVecs) ?? prepared[0].Embedding;
                    byte[] centroidBytes = FaceRecognitionService.SerializeEmbedding(centroid);
                    string primaryPortrait = existingOwnSamples.FirstOrDefault()?.AnhMau ?? prepared[0].PortraitBase64;
                    finalSampleCount = existingOwnSamples.Count;

                    if (existingSummary != null)
                    {
                        existingSummary.FaceEmbedding = centroidBytes;
                        existingSummary.AnhKhuonMatMau = primaryPortrait;
                        existingSummary.ModelVersion = FaceRecognitionService.CurrentModelVersion;
                        existingSummary.SoAnhMau = finalSampleCount;
                        existingSummary.NgayDangKy = now;
                        existingSummary.NguoiDangKyMaNV = callerAdminId;
                    }
                    else
                    {
                        _db.NhanVienKhuonMats.Add(new NhanVienKhuonMat
                        {
                            MaNV = maNV,
                            FaceEmbedding = centroidBytes,
                            AnhKhuonMatMau = primaryPortrait,
                            ModelVersion = FaceRecognitionService.CurrentModelVersion,
                            SoAnhMau = finalSampleCount,
                            NgayDangKy = now,
                            NguoiDangKyMaNV = callerAdminId
                        });
                    }

                    await _db.SaveChangesAsync(ct);

                    isInShift = await _db.ChamCongCas.AsNoTracking()
                        .AnyAsync(c => c.MaNV == maNV && c.ThoiGianCheckOut == null, ct);

                    await tx.CommitAsync(ct);
                    lockedNv = nv;
                    registeredAt = now;
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            bool isOnline = _presence.IsOnline(lockedNv!.MaNV);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                TrangThai = lockedNv.TrangThai,
                IsOnline = isOnline,
                IsInShift = isInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, isInShift),
                HasRegisteredFace = true,
                RegisteredFaceCount = finalSampleCount,
                EventMessage = null,
                Timestamp = registeredAt
            }, ct);

            var profileDto = await BuildFaceProfileDtoAsync(lockedNv, ct);
            string msg = replaceExisting
                ? $"Đã cập nhật hồ sơ khuôn mặt cho '{lockedNv.HoTen}' ({finalSampleCount} ảnh mẫu đa góc)."
                : $"Đã lưu thêm {prepared.Count} ảnh mẫu khuôn mặt cho '{lockedNv.HoTen}' (tổng {finalSampleCount}/{FaceRecognitionService.MaxSamplesPerStaff} ảnh).";

            return Ok(ApiResponse<StaffFaceProfileDto>.Ok(profileDto, msg));
        }

        // Quản lý xóa 1 ảnh mẫu cụ thể trong hồ sơ khuôn mặt của nhân viên
        [HttpDelete("{maNV}/face/{maMau:int}")]
        public async Task<IActionResult> DeleteSingleStaffFaceSample(int maNV, int maMau, CancellationToken ct)
        {
            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV, ct);
            if (nv == null)
                return NotFound(ApiResponse<StaffFaceProfileDto>.Fail("Không tìm thấy nhân viên."));

            var sample = await _db.NhanVienKhuonMatMaus.FirstOrDefaultAsync(m => m.MaNV == maNV && m.MaMau == maMau, ct);
            if (sample == null)
                return NotFound(ApiResponse<StaffFaceProfileDto>.Fail("Không tìm thấy ảnh mẫu khuôn mặt cần xóa."));

            _db.NhanVienKhuonMatMaus.Remove(sample);
            await _db.SaveChangesAsync(ct);

            var remaining = await _db.NhanVienKhuonMatMaus
                .Where(m => m.MaNV == maNV)
                .OrderBy(m => m.NgayTao)
                .ToListAsync(ct);

            var summary = await _db.NhanVienKhuonMats.FirstOrDefaultAsync(f => f.MaNV == maNV, ct);
            if (remaining.Count == 0)
            {
                if (summary != null) _db.NhanVienKhuonMats.Remove(summary);
            }
            else
            {
                var vecs = remaining
                    .Select(m => FaceRecognitionService.DeserializeEmbedding(m.FaceEmbedding))
                    .Where(v => v != null)
                    .Cast<float[]>()
                    .ToList();
                float[]? centroid = FaceRecognitionService.ComputePrototypeCentroid(vecs);
                if (summary != null && centroid != null)
                {
                    summary.FaceEmbedding = FaceRecognitionService.SerializeEmbedding(centroid);
                    summary.AnhKhuonMatMau = remaining[0].AnhMau;
                    summary.SoAnhMau = remaining.Count;
                    summary.ModelVersion = FaceRecognitionService.CurrentModelVersion;
                }
            }
            await _db.SaveChangesAsync(ct);

            bool isOnline = _presence.IsOnline(nv.MaNV);
            bool isInShift = await _db.ChamCongCas.AsNoTracking()
                .AnyAsync(c => c.MaNV == nv.MaNV && c.ThoiGianCheckOut == null, ct);

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = nv.MaNV,
                HoTen = nv.HoTen,
                TrangThai = nv.TrangThai,
                IsOnline = isOnline,
                IsInShift = isInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, isOnline, isInShift),
                HasRegisteredFace = remaining.Count > 0,
                RegisteredFaceCount = remaining.Count,
                EventMessage = null,
                Timestamp = DateTime.Now
            }, ct);

            var profileDto = await BuildFaceProfileDtoAsync(nv, ct);
            return Ok(ApiResponse<StaffFaceProfileDto>.Ok(profileDto,
                remaining.Count > 0
                    ? $"Đã xóa ảnh mẫu. Hồ sơ '{nv.HoTen}' còn {remaining.Count} ảnh mẫu."
                    : $"Đã xóa ảnh mẫu cuối cùng của '{nv.HoTen}'."));
        }

        // Quản lý xóa/đặt lại toàn bộ khuôn mặt mẫu của nhân viên
        [HttpDelete("{maNV}/face")]
        public async Task<IActionResult> DeleteStaffFace(int maNV, CancellationToken ct)
        {
            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV, ct);
            if (nv == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy nhân viên."));

            var samples = await _db.NhanVienKhuonMatMaus.Where(m => m.MaNV == maNV).ToListAsync(ct);
            var face = await _db.NhanVienKhuonMats.FirstOrDefaultAsync(f => f.MaNV == maNV, ct);
            if (face == null && samples.Count == 0)
                return BadRequest(ApiResponse<bool>.Fail($"Nhân viên '{nv.HoTen}' hiện chưa đăng ký khuôn mặt."));

            if (samples.Count > 0) _db.NhanVienKhuonMatMaus.RemoveRange(samples);
            if (face != null) _db.NhanVienKhuonMats.Remove(face);
            await _db.SaveChangesAsync(ct);

            bool isOnline = _presence.IsOnline(nv.MaNV);
            bool isInShift = await _db.ChamCongCas.AsNoTracking()
                .AnyAsync(c => c.MaNV == nv.MaNV && c.ThoiGianCheckOut == null, ct);

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = nv.MaNV,
                HoTen = nv.HoTen,
                TrangThai = nv.TrangThai,
                IsOnline = isOnline,
                IsInShift = isInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, isOnline, isInShift),
                HasRegisteredFace = false,
                RegisteredFaceCount = 0,
                EventMessage = null,
                Timestamp = DateTime.Now
            }, ct);

            return Ok(ApiResponse<bool>.Ok(true,
                $"Đã xóa toàn bộ khuôn mặt mẫu của '{nv.HoTen}'. Quản lý cần đăng ký lại khuôn mặt mới trước khi nhân viên đăng nhập."));
        }

        [HttpGet("face-policy")]
        public IActionResult GetFacePolicy()
        {
            return Ok(ApiResponse<object>.Ok(new
            {
                Enabled = _faceService.IsEnabled,
                AllowUploadForAllStaff = _faceService.AllowUploadForAllStaff,
                RequireLiveness = _faceService.RequireLiveness
            }));
        }

        [HttpPost("face-policy")]
        public IActionResult UpdateFacePolicy([FromBody] UpdateFacePolicyRequest req)
        {
            _faceService.SetRuntimePolicy(req.Enabled, req.AllowUploadForAllStaff, req.RequireLiveness);
            return Ok(ApiResponse<object>.Ok(new
            {
                Enabled = _faceService.IsEnabled,
                AllowUploadForAllStaff = _faceService.AllowUploadForAllStaff,
                RequireLiveness = _faceService.RequireLiveness
            }, $"Đã cập nhật chế độ Face AI: Enabled={_faceService.IsEnabled}, AllowUploadForAllStaff={_faceService.AllowUploadForAllStaff}, RequireLiveness={_faceService.RequireLiveness}."));
        }

        [HttpDelete("{maNV}")]
        public async Task<IActionResult> DeleteStaff(int maNV, [FromQuery] int? currentAdminId)
        {
            int? callerAdminId = CallerClaimsHelper.GetUserId(User);
            if (!callerAdminId.HasValue)
                return Unauthorized(ApiResponse<bool>.Fail("Phiên đăng nhập không hợp lệ."));
            if (maNV == callerAdminId.Value)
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

