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

        private StaffDto ToDto(NhanVien nv, ChamCongCa? openShift = null, DateTime? faceRegisteredAt = null)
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
                HasRegisteredFace = faceRegisteredAt.HasValue,
                FaceRegisteredAt = faceRegisteredAt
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

            var faceMap = await _db.NhanVienKhuonMats
                .AsNoTracking()
                .Select(f => new { f.MaNV, f.NgayDangKy })
                .ToDictionaryAsync(f => f.MaNV, f => (DateTime?)f.NgayDangKy);

            var list = entities
                .Select(nv => ToDto(nv, openShiftMap.GetValueOrDefault(nv.MaNV), faceMap.GetValueOrDefault(nv.MaNV)))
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

            var faceRegAt = await _db.NhanVienKhuonMats.AsNoTracking()
                .Where(f => f.MaNV == entity.MaNV)
                .Select(f => (DateTime?)f.NgayDangKy)
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift, faceRegAt);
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
                    HasRegisteredFace = dto.HasRegisteredFace,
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

            var faceRegAt = await _db.NhanVienKhuonMats.AsNoTracking()
                .Where(f => f.MaNV == entity.MaNV)
                .Select(f => (DateTime?)f.NgayDangKy)
                .FirstOrDefaultAsync();

            var dto = ToDto(entity, openShift, faceRegAt);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = dto.MaNV,
                HoTen = dto.HoTen,
                TrangThai = dto.TrangThai,
                IsOnline = dto.IsOnline,
                IsInShift = dto.IsInShift,
                ActivityStatusText = dto.ActivityStatusText,
                HasRegisteredFace = dto.HasRegisteredFace,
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

            var faceRegAt = await _db.NhanVienKhuonMats.AsNoTracking()
                .Where(f => f.MaNV == entity.MaNV)
                .Select(f => (DateTime?)f.NgayDangKy)
                .FirstOrDefaultAsync();

            return Ok(ApiResponse<StaffDto>.Ok(ToDto(entity, openShift, faceRegAt), $"Đã cập nhật phân quyền cho '{entity.HoTen}'."));
        }

        // Quản lý xem khuôn mặt danh tính duy nhất đã đăng ký của nhân viên
        [HttpGet("{maNV}/face")]
        public async Task<IActionResult> GetStaffFace(int maNV, CancellationToken ct)
        {
            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV, ct);
            if (nv == null)
                return NotFound(ApiResponse<StaffFaceProfileDto>.Fail("Không tìm thấy nhân viên."));

            var face = await _db.NhanVienKhuonMats.AsNoTracking().FirstOrDefaultAsync(f => f.MaNV == maNV, ct);
            return Ok(ApiResponse<StaffFaceProfileDto>.Ok(new StaffFaceProfileDto
            {
                MaNV = nv.MaNV,
                HoTen = nv.HoTen,
                HasRegisteredFace = face != null,
                NgayDangKy = face?.NgayDangKy,
                ModelVersion = face?.ModelVersion,
                AnhKhuonMatMauBase64 = face?.AnhKhuonMatMau
            }));
        }

        // Quản lý đăng ký hoặc cập nhật khuôn mặt danh tính duy nhất cho nhân viên (vẫn kiểm tra duy nhất 1 người & không trùng tài khoản khác)
        [HttpPost("{maNV}/face")]
        public async Task<IActionResult> RegisterStaffFace(int maNV, [FromBody] RegisterFaceRequest req, CancellationToken ct)
        {
            if (!FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out string normalizedPhoto, out byte[] photoBytes, out string? photoError))
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(photoError!));

            if (!FaceRecognitionService.ValidatePhotoSource(req.PhotoSource, out _, out string? sourceError))
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(sourceError!));

            var extraction = await _faceService.ExtractSingleFaceAsync(photoBytes, ct);
            if (!extraction.Success || extraction.Embedding == null || extraction.EmbeddingBytes == null)
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(extraction.ErrorMessage!));

            int? callerAdminId = CallerClaimsHelper.GetUserId(User);
            NhanVien? lockedNv = null;
            DateTime registeredAt = default;
            bool isInShift = false;
            bool wasUpdate = false;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                lockedNv = null;
                registeredAt = default;
                isInShift = false;
                wasUpdate = false;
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

                    var allFaces = await _db.NhanVienKhuonMats
                        .FromSqlRaw(@"
                            SELECT [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhKhuonMatMau], [ModelVersion], [NgayDangKy], [NguoiDangKyMaNV]
                            FROM [dbo].[NHANVIEN_KHUONMAT] WITH (UPDLOCK, HOLDLOCK)")
                        .AsNoTracking()
                        .ToListAsync(ct);

                    var duplicate = _faceService.FindDuplicateStaffFace(
                        extraction.Embedding,
                        allFaces.Where(f => f.MaNV != maNV).Select(f => (f.MaNV, f.FaceEmbedding)));

                    if (duplicate.HasValue)
                    {
                        var otherStaff = await _db.NhanViens.AsNoTracking()
                            .Where(x => x.MaNV == duplicate.Value.MaNV)
                            .Select(x => new { x.HoTen, x.Username })
                            .FirstOrDefaultAsync(ct);
                        string otherLabel = otherStaff != null ? $"{otherStaff.HoTen} ({otherStaff.Username})" : $"NV #{duplicate.Value.MaNV}";
                        int dupPct = FaceRecognitionService.ToSimilarityPercent(duplicate.Value.Similarity);

                        await tx.RollbackAsync(ct);
                        Console.WriteLine($"[FACE-DUP] Admin enroll NV #{maNV} trùng mặt với NV #{duplicate.Value.MaNV} ({dupPct}%)");
                        earlyFail = Conflict(ApiResponse<StaffFaceProfileDto>.Fail(
                            $"Khuôn mặt này đã được đăng ký cho tài khoản nhân viên khác ({otherLabel}, độ tương đồng {dupPct}%). Mỗi khuôn mặt chỉ được gắn với duy nhất 1 tài khoản!"));
                        return;
                    }

                    DateTime now = DateTime.Now;
                    var existing = await _db.NhanVienKhuonMats.FirstOrDefaultAsync(f => f.MaNV == maNV, ct);
                    if (existing != null)
                    {
                        wasUpdate = true;
                        existing.FaceEmbedding = extraction.EmbeddingBytes;
                        existing.AnhKhuonMatMau = normalizedPhoto;
                        existing.ModelVersion = FaceRecognitionService.CurrentModelVersion;
                        existing.NgayDangKy = now;
                        existing.NguoiDangKyMaNV = callerAdminId;
                    }
                    else
                    {
                        _db.NhanVienKhuonMats.Add(new NhanVienKhuonMat
                        {
                            MaNV = maNV,
                            FaceEmbedding = extraction.EmbeddingBytes,
                            AnhKhuonMatMau = normalizedPhoto,
                            ModelVersion = FaceRecognitionService.CurrentModelVersion,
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
                EventMessage = null,
                Timestamp = registeredAt
            }, ct);

            string msg = wasUpdate
                ? $"Đã cập nhật khuôn mặt danh tính duy nhất cho '{lockedNv.HoTen}'."
                : $"Đã đăng ký khuôn mặt danh tính duy nhất cho '{lockedNv.HoTen}'.";

            return Ok(ApiResponse<StaffFaceProfileDto>.Ok(new StaffFaceProfileDto
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                HasRegisteredFace = true,
                NgayDangKy = registeredAt,
                ModelVersion = FaceRecognitionService.CurrentModelVersion,
                AnhKhuonMatMauBase64 = normalizedPhoto
            }, msg));
        }

        // Quản lý xóa/đặt lại khuôn mặt mẫu của nhân viên
        [HttpDelete("{maNV}/face")]
        public async Task<IActionResult> DeleteStaffFace(int maNV, CancellationToken ct)
        {
            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV, ct);
            if (nv == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy nhân viên."));

            var face = await _db.NhanVienKhuonMats.FirstOrDefaultAsync(f => f.MaNV == maNV, ct);
            if (face == null)
                return BadRequest(ApiResponse<bool>.Fail($"Nhân viên '{nv.HoTen}' hiện chưa đăng ký khuôn mặt."));

            _db.NhanVienKhuonMats.Remove(face);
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
                EventMessage = null,
                Timestamp = DateTime.Now
            }, ct);

            return Ok(ApiResponse<bool>.Ok(true,
                $"Đã xóa khuôn mặt mẫu của '{nv.HoTen}'. Nhân viên có thể đăng ký lại khuôn mặt duy nhất ở lần vô ca tới hoặc Quản lý đăng ký trực tiếp."));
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

