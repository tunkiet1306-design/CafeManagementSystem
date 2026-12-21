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
        private const string UploadPhotoTag = "[Ảnh tải lên]";

        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly StaffPresenceRegistry _presence;
        private readonly NotificationStoreService _notifications;
        private readonly FaceRecognitionService _faceService;

        public ShiftsController(
            CafeDbContext db,
            IHubContext<CafeHub> hub,
            StaffPresenceRegistry presence,
            NotificationStoreService notifications,
            FaceRecognitionService faceService)
        {
            _db = db;
            _hub = hub;
            _presence = presence;
            _notifications = notifications;
            _faceService = faceService;
        }

        private async Task<(List<NhanVienKhuonMat> Summaries, List<NhanVienKhuonMatMau> Samples)> LockAndLoadAllFaceEmbeddingsAsync(CancellationToken ct)
        {
            var summaries = await _db.NhanVienKhuonMats
                .FromSqlRaw(@"
                    SELECT [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhKhuonMatMau], [ModelVersion], [SoAnhMau], [NgayDangKy], [NguoiDangKyMaNV]
                    FROM [dbo].[NHANVIEN_KHUONMAT] WITH (UPDLOCK, HOLDLOCK)")
                .AsNoTracking()
                .ToListAsync(ct);

            var samples = await _db.NhanVienKhuonMatMaus
                .FromSqlRaw(@"
                    SELECT [MaMau], [MaNV], [FaceEmbedding], CAST(N'' AS NVARCHAR(MAX)) AS [AnhMau], [NguonAnh], [GhiChuGoc], [DoTinCay], [ModelVersion], [NgayTao], [NguoiTaoMaNV]
                    FROM [dbo].[NHANVIEN_KHUONMAT_MAU] WITH (UPDLOCK, HOLDLOCK)")
                .AsNoTracking()
                .ToListAsync(ct);

            return (summaries, samples);
        }

        private async Task<(List<float[]> Samples, float[]? Centroid)> LoadOwnFaceProfileAsync(int maNV, CancellationToken ct)
        {
            var rawSamples = await _db.NhanVienKhuonMatMaus
                .AsNoTracking()
                .Where(m => m.MaNV == maNV)
                .Select(m => m.FaceEmbedding)
                .ToListAsync(ct);

            var summaryBytes = await _db.NhanVienKhuonMats
                .AsNoTracking()
                .Where(f => f.MaNV == maNV)
                .Select(f => f.FaceEmbedding)
                .FirstOrDefaultAsync(ct);

            var sampleVecs = rawSamples
                .Select(FaceRecognitionService.DeserializeEmbedding)
                .Where(v => v != null)
                .Cast<float[]>()
                .ToList();

            return (sampleVecs, FaceRecognitionService.DeserializeEmbedding(summaryBytes));
        }

        private async Task<string> ResolveStaffLabelAsync(int maNV, CancellationToken ct)
        {
            var info = await _db.NhanViens
                .AsNoTracking()
                .Where(x => x.MaNV == maNV)
                .Select(x => new { x.HoTen, x.Username })
                .FirstOrDefaultAsync(ct);

            return info != null ? $"{info.HoTen} ({info.Username})" : $"NV #{maNV}";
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
            AnhCheckOutBase64 = includePhotos ? c.AnhCheckOut : null,
            DoTuongDongCheckIn = c.DoTuongDongCheckIn,
            DoTuongDongCheckOut = c.DoTuongDongCheckOut,
            TrangThaiXacThucCheckIn = c.TrangThaiXacThucCheckIn,
            TrangThaiXacThucCheckOut = c.TrangThaiXacThucCheckOut
        };

        // Lấy trạng thái ca hiện tại và trạng thái đăng ký khuôn mặt danh tính của nhân viên đang đăng nhập
        [HttpGet("current")]
        public async Task<IActionResult> GetCurrentShift()
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<StaffCurrentShiftDto>.Fail("Phiên đăng nhập không hợp lệ."));

            var nv = await _db.NhanViens.AsNoTracking().FirstOrDefaultAsync(x => x.MaNV == maNV.Value);
            if (nv == null)
                return NotFound(ApiResponse<StaffCurrentShiftDto>.Fail("Không tìm thấy hồ sơ nhân viên."));

            DateTime now = DateTime.Now;
            DateTime today = now.Date;

            var openShifts = await _db.ChamCongCas
                .Include(c => c.NhanVien)
                .Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null)
                .OrderByDescending(c => c.ThoiGianCheckIn)
                .ToListAsync();

            var staleShifts = openShifts.Where(c => c.NgayLam < today).ToList();
            if (staleShifts.Count > 0)
            {
                foreach (var stale in staleShifts)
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
                await _db.SaveChangesAsync();
            }

            var openShift = openShifts.FirstOrDefault(c => c.NgayLam >= today);

            var faceRegisteredAt = await _db.NhanVienKhuonMats
                .AsNoTracking()
                .Where(f => f.MaNV == maNV.Value)
                .Select(f => (DateTime?)f.NgayDangKy)
                .FirstOrDefaultAsync();

            var monthStart = new DateTime(today.Year, today.Month, 1);
            var nextMonth = monthStart.AddMonths(1);
            var monthRecords = await _db.ChamCongCas
                .AsNoTracking()
                .Where(c => c.MaNV == maNV.Value && c.NgayLam >= monthStart && c.NgayLam < nextMonth)
                .Select(c => new { c.LuongCa, c.TienThuong })
                .ToListAsync();

            var defaultDef = ShiftSchedules.ResolveBestActiveShift(nv.CaLamViec, now);

            bool requireLiveness = _faceService.IsEnabled && _faceService.RequireLiveness;
            string? livenessChallenge = requireLiveness ? _faceService.IssueShiftLivenessChallenge(maNV.Value) : null;

            var dto = new StaffCurrentShiftDto
            {
                IsInShift = openShift != null,
                ActiveShift = openShift != null ? MapDto(openShift, includePhotos: false) : null,
                DefaultShiftName = defaultDef.Name,
                LuongTheoCa = nv.LuongTheoCa,
                LuongTheoGio = nv.LuongTheoGio,
                ShiftsThisMonth = monthRecords.Count,
                EstimatedSalaryThisMonth = monthRecords.Sum(x => x.LuongCa + x.TienThuong),
                HasRegisteredFace = faceRegisteredAt.HasValue,
                FaceRegisteredAt = faceRegisteredAt,
                FaceVerificationEnabled = _faceService.IsEnabled,
                AllowPhotoUploadFallback = nv.RoleID == 1 || _faceService.AllowUploadForAllStaff,
                RequireLivenessForWebcam = requireLiveness,
                LivenessChallenge = livenessChallenge,
                LivenessInstruction = livenessChallenge != null ? LivenessChallenges.GetInstruction(livenessChallenge) : null
            };

            return Ok(ApiResponse<StaffCurrentShiftDto>.Ok(dto));
        }

        // Cấp mới thử thách cử động Active Liveness ngẫu nhiên cho nhân viên đang chụp chấm công qua webcam
        [HttpGet("liveness-challenge")]
        public IActionResult GetLivenessChallenge()
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<LivenessChallengeDto>.Fail("Phiên đăng nhập không hợp lệ."));

            bool requireLiveness = _faceService.IsEnabled && _faceService.RequireLiveness;
            string challenge = requireLiveness
                ? _faceService.IssueShiftLivenessChallenge(maNV.Value)
                : LivenessChallenges.TurnLeft;

            return Ok(ApiResponse<LivenessChallengeDto>.Ok(new LivenessChallengeDto
            {
                RequireLivenessForWebcam = requireLiveness,
                Challenge = challenge,
                Instruction = LivenessChallenges.GetInstruction(challenge)
            }));
        }

        // Nhân viên tự đăng ký khuôn mặt danh tính duy nhất (chỉ được đăng ký 1 lần khi chưa có; muốn đổi phải nhờ Quản lý)
        [HttpPost("register-face")]
        public async Task<IActionResult> RegisterOwnFace([FromBody] RegisterFaceRequest req, CancellationToken ct)
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<StaffFaceProfileDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (!FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out string normalizedPhoto, out byte[] photoBytes, out string? photoError))
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(photoError!));

            if (!FaceRecognitionService.ValidatePhotoSource(req.PhotoSource, out bool isUpload, out string? sourceError))
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(sourceError!));

            var extraction = await _faceService.ExtractSingleFaceAsync(photoBytes, isUploadPhoto: isUpload, ct);
            if (!extraction.Success || extraction.Embedding == null || extraction.EmbeddingBytes == null)
                return BadRequest(ApiResponse<StaffFaceProfileDto>.Fail(extraction.ErrorMessage!));

            NhanVien? lockedNv = null;
            DateTime registeredAt = default;
            bool isInShift = false;
            IActionResult? earlyFail = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    _db.ChangeTracker.Clear();
                    lockedNv = null;
                    registeredAt = default;
                    isInShift = false;
                    earlyFail = null;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                    try
                    {
                        var nv = await _db.NhanViens
                            .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {maNV.Value}")
                            .FirstOrDefaultAsync(ct);

                        if (nv == null || !nv.TrangThai)
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = BadRequest(ApiResponse<StaffFaceProfileDto>.Fail("Tài khoản nhân viên không hợp lệ hoặc đã bị khóa."));
                            return;
                        }

                        if (isUpload && nv.RoleID != 1 && !_faceService.AllowUploadForAllStaff)
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = StatusCode(403, ApiResponse<StaffFaceProfileDto>.Fail(
                                "Chỉ Quản lý mới được phép tải ảnh từ máy tính; Thu ngân và Pha chế phải chụp trực tiếp từ webcam."));
                            return;
                        }

                        var (allSummaries, allSamples) = await LockAndLoadAllFaceEmbeddingsAsync(ct);
                        if (allSummaries.Any(f => f.MaNV == nv.MaNV) || allSamples.Any(m => m.MaNV == nv.MaNV))
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = Conflict(ApiResponse<StaffFaceProfileDto>.Fail(
                                "Tài khoản này đã đăng ký khuôn mặt danh tính duy nhất rồi. Nếu cần thay đổi, vui lòng liên hệ Quản lý để đặt lại."));
                            return;
                        }

                        var otherVectors = allSummaries.Where(f => f.MaNV != nv.MaNV).Select(f => (f.MaNV, f.FaceEmbedding))
                            .Concat(allSamples.Where(m => m.MaNV != nv.MaNV).Select(m => (m.MaNV, m.FaceEmbedding)));

                        var duplicate = _faceService.FindDuplicateStaffFace(extraction.Embedding, otherVectors);

                        if (duplicate.HasValue)
                        {
                            string otherLabel = await ResolveStaffLabelAsync(duplicate.Value.MaNV, ct);
                            int dupPct = FaceRecognitionService.ToSimilarityPercent(duplicate.Value.Similarity);
                            await tx.RollbackAsync(ct);
                            Console.WriteLine($"[FACE-DUP] RegisterOwnFace NV #{nv.MaNV} trùng mặt với NV #{duplicate.Value.MaNV} ({dupPct}%)");
                            earlyFail = Conflict(ApiResponse<StaffFaceProfileDto>.Fail(
                                $"Khuôn mặt này đã được đăng ký cho tài khoản khác ({otherLabel}, độ tương đồng {dupPct}%). Mỗi khuôn mặt chỉ được gắn với duy nhất 1 tài khoản!"));
                            return;
                        }

                        DateTime now = DateTime.Now;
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
                            GhiChuGoc = "Đăng ký khuôn mặt gốc",
                            DoTinCay = Math.Round(extraction.DetectionConfidence, 4),
                            ModelVersion = FaceRecognitionService.CurrentModelVersion,
                            NgayTao = now,
                            NguoiTaoMaNV = nv.MaNV
                        });

                        await _db.SaveChangesAsync(ct);

                        isInShift = await _db.ChamCongCas.AsNoTracking()
                            .AnyAsync(c => c.MaNV == nv.MaNV && c.ThoiGianCheckOut == null, ct);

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
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                return Conflict(ApiResponse<StaffFaceProfileDto>.Fail("Tài khoản này đã đăng ký khuôn mặt danh tính rồi."));
            }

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
                EventMessage = $"{lockedNv.HoTen} đã đăng ký khuôn mặt danh tính duy nhất cho tài khoản.",
                Timestamp = registeredAt
            }, ct);

            return Ok(ApiResponse<StaffFaceProfileDto>.Ok(new StaffFaceProfileDto
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                HasRegisteredFace = true,
                NgayDangKy = registeredAt,
                ModelVersion = FaceRecognitionService.CurrentModelVersion
            }, $"Đã khóa khuôn mặt danh tính duy nhất cho tài khoản '{lockedNv.HoTen}'."));
        }

        // Xác nhận vô ca (Check-in kèm xác thực danh tính khuôn mặt AI — 1 tài khoản chỉ duy nhất 1 khuôn mặt)
        [HttpPost("check-in")]
        public async Task<IActionResult> CheckIn([FromBody] ShiftCheckInRequest req, CancellationToken ct)
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<ShiftAttendanceDto>.Fail("Phiên đăng nhập không hợp lệ."));

            bool faceEnabled = _faceService.IsEnabled;
            string? normalizedPhoto = null;
            bool isUpload = false;
            bool livenessVerified = false;
            FaceExtractionResult? extraction = null;

            if (faceEnabled)
            {
                if (!FaceRecognitionService.ValidatePhotoSource(req.PhotoSource, out isUpload, out string? sourceError))
                    return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(sourceError!));

                if (!isUpload && _faceService.RequireLiveness)
                {
                    if (!FaceRecognitionService.ValidateLivenessFrameSet(
                            req.AnhKhuonMatBase64,
                            req.LivenessFramesBase64,
                            out string validPrimary,
                            out var frameBytesList,
                            out string? livenessFrameErr))
                    {
                        return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(livenessFrameErr!));
                    }

                    normalizedPhoto = validPrimary;
                    string expectedChallenge = _faceService.ResolveShiftLivenessChallenge(maNV.Value, req.LivenessChallenge)
                        ?? LivenessChallenges.Normalize(req.LivenessChallenge);

                    var livenessResult = await _faceService.VerifyActiveLivenessAndExtractAsync(frameBytesList, expectedChallenge, ct);
                    if (!livenessResult.Success || livenessResult.PrimaryExtraction == null)
                        return StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(livenessResult.ErrorMessage!));

                    extraction = livenessResult.PrimaryExtraction;
                    livenessVerified = true;
                }
                else
                {
                    if (!FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out string validPhoto, out byte[] photoBytes, out string? photoError))
                        return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(photoError!));
                    normalizedPhoto = validPhoto;

                    // Trích xuất đặc trưng khuôn mặt AI TRƯỚC khi mở transaction SQL để không giữ khóa DB
                    extraction = await _faceService.ExtractSingleFaceAsync(photoBytes, isUploadPhoto: isUpload, ct);
                }

                if (!extraction.Success || extraction.Embedding == null || extraction.EmbeddingBytes == null)
                    return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(extraction.ErrorMessage!));
            }
            else if (!string.IsNullOrWhiteSpace(req.AnhKhuonMatBase64)
                     && FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out string optPhoto, out _, out _))
            {
                normalizedPhoto = optPhoto;
            }

            NhanVien? lockedNv = null;
            ChamCongCa? savedRecord = null;
            ShiftSchedules.ShiftDefinition? resolvedShift = null;
            string checkInEval = string.Empty;
            DateTime checkInTime = default;
            bool enrolledOnCheckIn = false;
            int verifiedPercent = 100;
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
                    enrolledOnCheckIn = false;
                    verifiedPercent = 100;
                    earlyFail = null;

                    await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                    try
                    {
                        var nv = await _db.NhanViens
                            .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {maNV.Value}")
                            .FirstOrDefaultAsync(ct);

                        if (nv == null || !nv.TrangThai)
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Tài khoản nhân viên không hợp lệ hoặc đã bị khóa."));
                            return;
                        }

                        if (faceEnabled && isUpload && nv.RoleID != 1 && !_faceService.AllowUploadForAllStaff)
                        {
                            await tx.RollbackAsync(ct);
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
                                await tx.RollbackAsync(ct);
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
                            await tx.RollbackAsync(ct);
                            earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(windowError!));
                            return;
                        }

                        var openShifts = await _db.ChamCongCas
                            .Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null)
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

                        if (openShifts.Any(c => c.NgayLam >= today))
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail(
                                "Bạn đang ở trong một ca làm việc hôm nay chưa check-out. Vui lòng xác nhận tan ca trước khi vào ca mới."));
                            return;
                        }

                        var todayShiftNames = await _db.ChamCongCas
                            .AsNoTracking()
                            .Where(c => c.MaNV == maNV.Value && c.NgayLam == today)
                            .Select(c => c.TenCa)
                            .ToListAsync(ct);

                        if (todayShiftNames.Any(t => string.Equals(t, shiftDef.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            await tx.RollbackAsync(ct);
                            earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail($"Bạn đã xác nhận vô {shiftDef.Name} trong ngày hôm nay rồi."));
                            return;
                        }

                        foreach (string existingName in todayShiftNames)
                        {
                            if (ShiftSchedules.TryResolveKnownShift(existingName, out var existingDef) &&
                                ShiftSchedules.HasTimeOverlap(shiftDef, existingDef))
                            {
                                await tx.RollbackAsync(ct);
                                earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail(
                                    $"{shiftDef.DisplayLabel} bị trùng khung giờ với {existingDef.DisplayLabel} bạn đã chấm công trong ngày hôm nay."));
                                return;
                            }
                        }

                        // === XÁC THỰC DANH TÍNH KHUÔN MẶT ĐA MẪU (1 TÀI KHOẢN = 1 NGƯỜI DUY NHẤT) ===
                        double? verifySimilarity = null;
                        string verifyStatus;

                        if (!faceEnabled)
                        {
                            verifyStatus = "Chế độ dự phòng (tắt Face AI)";
                            verifiedPercent = 100;
                        }
                        else
                        {
                        var (ownSamples, ownCentroid) = await LoadOwnFaceProfileAsync(nv.MaNV, ct);

                        if (ownSamples.Count > 0 || ownCentroid != null)
                        {
                            var match = FaceRecognitionService.EvaluateProfileMatch(extraction!.Embedding!, ownSamples, ownCentroid);
                            int pct = FaceRecognitionService.ToSimilarityPercent(match.FinalScore);
                            int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.MatchThreshold);

                            if (match.FinalScore < _faceService.MatchThreshold)
                            {
                                await tx.RollbackAsync(ct);
                                Console.WriteLine($"[FACE-REJECT] CheckIn NV #{nv.MaNV} ({nv.HoTen}) final={match.FinalScore:F3} < {_faceService.MatchThreshold:F2}");
                                earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                                    $"Xác thực khuôn mặt thất bại! Khuôn mặt chụp không khớp với khuôn mặt đã đăng ký của '{nv.HoTen}' (độ tương đồng: {pct}%, yêu cầu tối thiểu: {reqPct}%). Mỗi tài khoản chỉ được xác thực bằng 1 khuôn mặt duy nhất."));
                                return;
                            }

                            verifySimilarity = Math.Round(match.FinalScore, 4);
                            verifyStatus = livenessVerified ? $"Đã xác thực ({pct}%) • Liveness OK" : $"Đã xác thực ({pct}%)";
                            verifiedPercent = pct;
                        }
                        else
                        {
                            // Đăng ký khuôn mặt gốc lần đầu — khóa đồng thời bảng tổng hợp & bảng mẫu
                            var (allSummaries, allSamples) = await LockAndLoadAllFaceEmbeddingsAsync(ct);
                            var ownAfterSamples = allSamples
                                .Where(m => m.MaNV == nv.MaNV)
                                .Select(m => FaceRecognitionService.DeserializeEmbedding(m.FaceEmbedding))
                                .Where(v => v != null)
                                .Cast<float[]>()
                                .ToList();
                            var ownAfterCentroid = FaceRecognitionService.DeserializeEmbedding(
                                allSummaries.FirstOrDefault(f => f.MaNV == nv.MaNV)?.FaceEmbedding);

                            if (ownAfterSamples.Count > 0 || ownAfterCentroid != null)
                            {
                                var match = FaceRecognitionService.EvaluateProfileMatch(extraction!.Embedding!, ownAfterSamples, ownAfterCentroid);
                                int pct = FaceRecognitionService.ToSimilarityPercent(match.FinalScore);
                                int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.MatchThreshold);

                                if (match.FinalScore < _faceService.MatchThreshold)
                                {
                                    await tx.RollbackAsync(ct);
                                    earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                                        $"Xác thực khuôn mặt thất bại! Khuôn mặt chụp không khớp với khuôn mặt đã đăng ký của '{nv.HoTen}' (độ tương đồng: {pct}%, yêu cầu tối thiểu: {reqPct}%)."));
                                    return;
                                }

                                verifySimilarity = Math.Round(match.FinalScore, 4);
                                verifyStatus = $"Đã xác thực ({pct}%)";
                                verifiedPercent = pct;
                            }
                            else
                            {
                                var otherVectors = allSummaries.Where(f => f.MaNV != nv.MaNV).Select(f => (f.MaNV, f.FaceEmbedding))
                                    .Concat(allSamples.Where(m => m.MaNV != nv.MaNV).Select(m => (m.MaNV, m.FaceEmbedding)));

                                var duplicate = _faceService.FindDuplicateStaffFace(extraction!.Embedding!, otherVectors);

                                if (duplicate.HasValue)
                                {
                                    string otherLabel = await ResolveStaffLabelAsync(duplicate.Value.MaNV, ct);
                                    int dupPct = FaceRecognitionService.ToSimilarityPercent(duplicate.Value.Similarity);
                                    await tx.RollbackAsync(ct);
                                    Console.WriteLine($"[FACE-DUP] CheckIn Enroll NV #{nv.MaNV} trùng mặt với NV #{duplicate.Value.MaNV} ({dupPct}%)");
                                    earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail(
                                        $"Khuôn mặt này đã được đăng ký cho tài khoản nhân viên khác ({otherLabel}, độ tương đồng {dupPct}%). Mỗi khuôn mặt chỉ được gắn với duy nhất 1 tài khoản!"));
                                    return;
                                }

                                string portraitPhoto = extraction.CroppedPortraitBase64 ?? normalizedPhoto!;
                                _db.NhanVienKhuonMats.Add(new NhanVienKhuonMat
                                {
                                    MaNV = nv.MaNV,
                                    FaceEmbedding = extraction.EmbeddingBytes!,
                                    AnhKhuonMatMau = portraitPhoto,
                                    ModelVersion = FaceRecognitionService.CurrentModelVersion,
                                    SoAnhMau = 1,
                                    NgayDangKy = now,
                                    NguoiDangKyMaNV = nv.MaNV
                                });
                                _db.NhanVienKhuonMatMaus.Add(new NhanVienKhuonMatMau
                                {
                                    MaNV = nv.MaNV,
                                    FaceEmbedding = extraction.EmbeddingBytes!,
                                    AnhMau = portraitPhoto,
                                    NguonAnh = isUpload ? "Upload" : "Webcam",
                                    GhiChuGoc = "Đăng ký gốc khi vô ca",
                                    DoTinCay = Math.Round(extraction.DetectionConfidence, 4),
                                    ModelVersion = FaceRecognitionService.CurrentModelVersion,
                                    NgayTao = now,
                                    NguoiTaoMaNV = nv.MaNV
                                });

                                verifySimilarity = 1.0;
                                verifyStatus = "Đăng ký khuôn mặt gốc";
                                enrolledOnCheckIn = true;
                                verifiedPercent = 100;
                            }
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
                            GhiChuQuanLy = note,
                            DoTuongDongCheckIn = verifySimilarity,
                            TrangThaiXacThucCheckIn = verifyStatus
                        };

                        _db.ChamCongCas.Add(record);
                        await _db.SaveChangesAsync(ct);
                        await tx.CommitAsync(ct);

                        record.NhanVien = nv;
                        lockedNv = nv;
                        savedRecord = record;
                        resolvedShift = shiftDef;
                        checkInEval = eval;
                        checkInTime = now;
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
                return Conflict(ApiResponse<ShiftAttendanceDto>.Fail("Bạn đã xác nhận vô ca làm việc này trong ngày hôm nay rồi."));
            }

            if (earlyFail != null)
                return earlyFail;

            if (livenessVerified)
                _faceService.ConsumeShiftLivenessChallenge(maNV.Value);

            bool isOnline = _presence.IsOnline(lockedNv!.MaNV);
            string faceNote = !faceEnabled
                ? "Chế độ dự phòng (tắt Face AI)"
                : (enrolledOnCheckIn ? "Đăng ký khuôn mặt gốc" : (livenessVerified ? $"Khớp mặt {verifiedPercent}% • Liveness OK" : $"Khớp khuôn mặt {verifiedPercent}%"));
            string checkInMsg = $"{lockedNv.HoTen} xác nhận vô {resolvedShift!.Name} lúc {checkInTime:HH:mm} ({checkInEval} • {faceNote}).";
            await _notifications.SaveAsync("Admin", "Chấm công ca làm", checkInMsg, "Info", "staff");
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                TrangThai = lockedNv.TrangThai,
                IsOnline = isOnline,
                IsInShift = true,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, isInShift: true),
                HasRegisteredFace = faceEnabled ? true : null,
                EventMessage = checkInMsg,
                Timestamp = checkInTime
            }, ct);

            Console.WriteLine($"[SHIFT] NV #{lockedNv.MaNV} ({lockedNv.HoTen}) check-in {resolvedShift.Name} luc {checkInTime:HH:mm} - {checkInEval} - {faceNote} - Don gia: {savedRecord!.DonGiaGio:N0}d/h");

            string replyMsg = !faceEnabled
                ? $"Đã xác nhận vô {resolvedShift.Name} (chế độ dự phòng tắt Face AI) lúc {checkInTime:HH:mm} ({checkInEval}) • Đơn giá: {savedRecord.DonGiaGio:N0} đ/giờ."
                : (enrolledOnCheckIn
                    ? $"Đã đăng ký khuôn mặt gốc duy nhất & xác nhận vô {resolvedShift.Name} lúc {checkInTime:HH:mm} ({checkInEval}) • Đơn giá: {savedRecord.DonGiaGio:N0} đ/giờ."
                    : $"Xác thực khuôn mặt thành công ({verifiedPercent}%) • Đã vô {resolvedShift.Name} lúc {checkInTime:HH:mm} ({checkInEval}) • Đơn giá: {savedRecord.DonGiaGio:N0} đ/giờ.");

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(savedRecord, includePhotos: false),
                replyMsg));
        }

        // Xác nhận tan ca (Check-out kèm xác thực danh tính khuôn mặt AI)
        [HttpPost("check-out")]
        public async Task<IActionResult> CheckOut([FromBody] ShiftCheckOutRequest req, CancellationToken ct)
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<ShiftAttendanceDto>.Fail("Phiên đăng nhập không hợp lệ."));

            bool faceEnabled = _faceService.IsEnabled;
            string? normalizedPhoto = null;
            bool isUpload = false;
            bool livenessVerified = false;
            FaceExtractionResult? extraction = null;
            float[]? legacyCheckInEmbedding = null;

            if (faceEnabled)
            {
                if (!FaceRecognitionService.ValidatePhotoSource(req.PhotoSource, out isUpload, out string? sourceError))
                    return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(sourceError!));

                if (!isUpload && _faceService.RequireLiveness)
                {
                    if (!FaceRecognitionService.ValidateLivenessFrameSet(
                            req.AnhKhuonMatBase64,
                            req.LivenessFramesBase64,
                            out string validPrimary,
                            out var frameBytesList,
                            out string? livenessFrameErr))
                    {
                        return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(livenessFrameErr!));
                    }

                    normalizedPhoto = validPrimary;
                    string expectedChallenge = _faceService.ResolveShiftLivenessChallenge(maNV.Value, req.LivenessChallenge)
                        ?? LivenessChallenges.Normalize(req.LivenessChallenge);

                    var livenessResult = await _faceService.VerifyActiveLivenessAndExtractAsync(frameBytesList, expectedChallenge, ct);
                    if (!livenessResult.Success || livenessResult.PrimaryExtraction == null)
                        return StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(livenessResult.ErrorMessage!));

                    extraction = livenessResult.PrimaryExtraction;
                    livenessVerified = true;
                }
                else
                {
                    if (!FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out string validPhoto, out byte[] photoBytes, out string? photoError))
                        return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(photoError!));
                    normalizedPhoto = validPhoto;

                    // Trích xuất đặc trưng khuôn mặt AI TRƯỚC khi mở transaction SQL
                    extraction = await _faceService.ExtractSingleFaceAsync(photoBytes, isUploadPhoto: isUpload, ct);
                }

                if (!extraction.Success || extraction.Embedding == null || extraction.EmbeddingBytes == null)
                    return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(extraction.ErrorMessage!));

                // Hỗ trợ chuyển tiếp cho các ca mở trước khi triển khai tính năng định danh khuôn mặt:
                // nếu tài khoản chưa có khuôn mặt gốc trong NHANVIEN_KHUONMAT, trích xuất sẵn khuôn mặt từ ảnh check-in cũ (nếu có) ngoài transaction.
                bool hasRegisteredFaceHint = await _db.NhanVienKhuonMatMaus.AsNoTracking().AnyAsync(m => m.MaNV == maNV.Value, ct)
                                          || await _db.NhanVienKhuonMats.AsNoTracking().AnyAsync(f => f.MaNV == maNV.Value, ct);

                if (!hasRegisteredFaceHint)
                {
                    var openQuery = _db.ChamCongCas.AsNoTracking().Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null);
                    string? legacyCheckInBase64 = req.MaChamCong.HasValue
                        ? await openQuery.Where(c => c.MaChamCong == req.MaChamCong.Value).Select(c => c.AnhCheckIn).FirstOrDefaultAsync(ct)
                        : await openQuery.OrderByDescending(c => c.ThoiGianCheckIn).Select(c => c.AnhCheckIn).FirstOrDefaultAsync(ct);

                    if (FaceRecognitionService.ValidatePhotoBase64(legacyCheckInBase64, out _, out byte[] legacyBytes, out _))
                    {
                        var legacyExtract = await _faceService.ExtractSingleFaceAsync(legacyBytes, isUploadPhoto: true, ct);
                        if (legacyExtract.Success && legacyExtract.Embedding != null)
                            legacyCheckInEmbedding = legacyExtract.Embedding;
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(req.AnhKhuonMatBase64)
                     && FaceRecognitionService.ValidatePhotoBase64(req.AnhKhuonMatBase64, out string optPhoto, out _, out _))
            {
                normalizedPhoto = optPhoto;
            }

            NhanVien? lockedNv = null;
            ChamCongCa? savedRecord = null;
            string checkOutEval = string.Empty;
            DateTime checkOutTime = default;
            bool stillInShift = false;
            int verifiedPercent = 100;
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
                verifiedPercent = 100;
                earlyFail = null;

                await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                try
                {
                    var nv = await _db.NhanViens
                        .FromSqlInterpolated($"SELECT * FROM NHANVIEN WITH (UPDLOCK, ROWLOCK) WHERE MaNV = {maNV.Value}")
                        .FirstOrDefaultAsync(ct);

                    if (nv == null)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = NotFound(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy hồ sơ nhân viên."));
                        return;
                    }

                    if (faceEnabled && isUpload && nv.RoleID != 1 && !_faceService.AllowUploadForAllStaff)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                            "Chỉ Quản lý mới được phép tải ảnh từ máy tính; Thu ngân và Pha chế phải chụp trực tiếp từ webcam."));
                        return;
                    }

                    var query = _db.ChamCongCas.Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null);
                    var record = req.MaChamCong.HasValue
                        ? await query.FirstOrDefaultAsync(c => c.MaChamCong == req.MaChamCong.Value, ct)
                        : await query.OrderByDescending(c => c.ThoiGianCheckIn).FirstOrDefaultAsync(ct);

                    if (record == null)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy ca làm việc đang mở để xác nhận tan ca."));
                        return;
                    }

                    DateTime now = DateTime.Now;
                    if ((now - record.ThoiGianCheckIn).TotalMinutes < 15.0)
                    {
                        await tx.RollbackAsync(ct);
                        earlyFail = BadRequest(ApiResponse<ShiftAttendanceDto>.Fail(
                            "Chưa đủ 15 phút kể từ lúc check-in để tự tan ca. Nếu chấm công nhầm, vui lòng liên hệ Quản lý để hủy ca nhầm."));
                        return;
                    }

                    // === XÁC THỰC DANH TÍNH KHUÔN MẶT TAN CA ĐA MẪU ===
                    double? verifySimilarity = null;
                    string verifyStatus;

                    if (!faceEnabled)
                    {
                        verifyStatus = "Chế độ dự phòng (tắt Face AI)";
                        verifiedPercent = 100;
                    }
                    else
                    {
                    var (ownSamples, ownCentroid) = await LoadOwnFaceProfileAsync(nv.MaNV, ct);

                    if (ownSamples.Count > 0 || ownCentroid != null)
                    {
                        var match = FaceRecognitionService.EvaluateProfileMatch(extraction!.Embedding!, ownSamples, ownCentroid);
                        int pct = FaceRecognitionService.ToSimilarityPercent(match.FinalScore);
                        int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.MatchThreshold);

                        if (match.FinalScore < _faceService.MatchThreshold)
                        {
                            await tx.RollbackAsync(ct);
                            Console.WriteLine($"[FACE-REJECT] CheckOut NV #{nv.MaNV} ({nv.HoTen}) final={match.FinalScore:F3} < {_faceService.MatchThreshold:F2}");
                            earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                                $"Xác thực khuôn mặt tan ca thất bại! Khuôn mặt chụp không khớp với khuôn mặt đã đăng ký của '{nv.HoTen}' (độ tương đồng: {pct}%, yêu cầu tối thiểu: {reqPct}%). Không thể tan ca hộ bằng khuôn mặt khác!"));
                            return;
                        }

                        verifySimilarity = Math.Round(match.FinalScore, 4);
                        verifyStatus = $"Đã xác thực ({pct}%)";
                        verifiedPercent = pct;
                    }
                    else
                    {
                        if (legacyCheckInEmbedding != null)
                        {
                            float sim = FaceRecognitionService.ComputeCosineSimilarity(extraction!.Embedding!, legacyCheckInEmbedding);
                            int pct = FaceRecognitionService.ToSimilarityPercent(sim);
                            int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.MatchThreshold);
                            if (sim < _faceService.MatchThreshold)
                            {
                                await tx.RollbackAsync(ct);
                                Console.WriteLine($"[FACE-REJECT] Legacy CheckOut NV #{nv.MaNV} ({nv.HoTen}) sim={sim:F3}");
                                earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                                    $"Khuôn mặt tan ca không khớp với khuôn mặt lúc vô ca (độ tương đồng: {pct}%, yêu cầu tối thiểu: {reqPct}%). Không thể tan ca hộ!"));
                                return;
                            }

                            verifySimilarity = Math.Round(sim, 4);
                            verifyStatus = $"Đã xác thực ({pct}%) & đăng ký gốc";
                            verifiedPercent = pct;
                        }
                        else
                        {
                            verifySimilarity = 1.0;
                            verifyStatus = "Đăng ký khuôn mặt gốc";
                            verifiedPercent = 100;
                        }

                        var (allSummaries, allSamples) = await LockAndLoadAllFaceEmbeddingsAsync(ct);
                        var ownAfterSamples = allSamples
                            .Where(m => m.MaNV == nv.MaNV)
                            .Select(m => FaceRecognitionService.DeserializeEmbedding(m.FaceEmbedding))
                            .Where(v => v != null)
                            .Cast<float[]>()
                            .ToList();
                        var ownAfterCentroid = FaceRecognitionService.DeserializeEmbedding(
                            allSummaries.FirstOrDefault(f => f.MaNV == nv.MaNV)?.FaceEmbedding);

                        if (ownAfterSamples.Count > 0 || ownAfterCentroid != null)
                        {
                            var match = FaceRecognitionService.EvaluateProfileMatch(extraction!.Embedding!, ownAfterSamples, ownAfterCentroid);
                            int pct = FaceRecognitionService.ToSimilarityPercent(match.FinalScore);
                            int reqPct = FaceRecognitionService.ToSimilarityPercent(_faceService.MatchThreshold);
                            if (match.FinalScore < _faceService.MatchThreshold)
                            {
                                await tx.RollbackAsync(ct);
                                earlyFail = StatusCode(403, ApiResponse<ShiftAttendanceDto>.Fail(
                                    $"Xác thực khuôn mặt tan ca thất bại! Khuôn mặt chụp không khớp với khuôn mặt đã đăng ký của '{nv.HoTen}' (độ tương đồng: {pct}%, yêu cầu tối thiểu: {reqPct}%)."));
                                return;
                            }

                            verifySimilarity = Math.Round(match.FinalScore, 4);
                            verifyStatus = livenessVerified ? $"Đã xác thực ({pct}%) • Liveness OK" : $"Đã xác thực ({pct}%)";
                            verifiedPercent = pct;
                        }
                        else
                        {
                            var otherVectors = allSummaries.Where(f => f.MaNV != nv.MaNV).Select(f => (f.MaNV, f.FaceEmbedding))
                                .Concat(allSamples.Where(m => m.MaNV != nv.MaNV).Select(m => (m.MaNV, m.FaceEmbedding)));

                            var duplicate = _faceService.FindDuplicateStaffFace(extraction!.Embedding!, otherVectors);

                            if (duplicate.HasValue)
                            {
                                string otherLabel = await ResolveStaffLabelAsync(duplicate.Value.MaNV, ct);
                                int dupPct = FaceRecognitionService.ToSimilarityPercent(duplicate.Value.Similarity);
                                await tx.RollbackAsync(ct);
                                earlyFail = Conflict(ApiResponse<ShiftAttendanceDto>.Fail(
                                    $"Khuôn mặt này đã được đăng ký cho tài khoản nhân viên khác ({otherLabel}, độ tương đồng {dupPct}%). Mỗi khuôn mặt chỉ được gắn với duy nhất 1 tài khoản!"));
                                return;
                            }

                            string portraitPhoto = extraction.CroppedPortraitBase64 ?? normalizedPhoto!;
                            _db.NhanVienKhuonMats.Add(new NhanVienKhuonMat
                            {
                                MaNV = nv.MaNV,
                                FaceEmbedding = extraction.EmbeddingBytes!,
                                AnhKhuonMatMau = portraitPhoto,
                                ModelVersion = FaceRecognitionService.CurrentModelVersion,
                                SoAnhMau = 1,
                                NgayDangKy = now,
                                NguoiDangKyMaNV = nv.MaNV
                            });
                            _db.NhanVienKhuonMatMaus.Add(new NhanVienKhuonMatMau
                            {
                                MaNV = nv.MaNV,
                                FaceEmbedding = extraction.EmbeddingBytes!,
                                AnhMau = portraitPhoto,
                                NguonAnh = isUpload ? "Upload" : "Webcam",
                                GhiChuGoc = "Đăng ký gốc khi tan ca",
                                DoTinCay = Math.Round(extraction.DetectionConfidence, 4),
                                ModelVersion = FaceRecognitionService.CurrentModelVersion,
                                NgayTao = now,
                                NguoiTaoMaNV = nv.MaNV
                            });
                        }
                    }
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
                    record.DoTuongDongCheckOut = verifySimilarity;
                    record.TrangThaiXacThucCheckOut = verifyStatus;

                    if (!string.IsNullOrWhiteSpace(req.GhiChu))
                    {
                        string extra = req.GhiChu.Trim();
                        record.GhiChuQuanLy = string.IsNullOrWhiteSpace(record.GhiChuQuanLy)
                            ? extra
                            : $"{record.GhiChuQuanLy} | Tan ca: {extra}";
                    }
                    record.GhiChuQuanLy = TagUploadAndClampNote(record.GhiChuQuanLy, nv.RoleID == 1 && isUpload);

                    await _db.SaveChangesAsync(ct);

                    stillInShift = await _db.ChamCongCas.AsNoTracking()
                        .AnyAsync(c => c.MaNV == record.MaNV && c.ThoiGianCheckOut == null && c.NgayLam >= now.Date, ct);

                    await tx.CommitAsync(ct);

                    record.NhanVien = nv;
                    lockedNv = nv;
                    savedRecord = record;
                    checkOutEval = eval;
                    checkOutTime = now;
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            });

            if (earlyFail != null)
                return earlyFail;

            if (livenessVerified)
                _faceService.ConsumeShiftLivenessChallenge(maNV.Value);

            bool isOnline = _presence.IsOnline(lockedNv!.MaNV);
            string durText = ShiftSchedules.FormatDuration(savedRecord!.SoPhutLamThucTe);
            string faceSummary = faceEnabled
                ? (livenessVerified ? $"Khớp mặt {verifiedPercent}% • Liveness OK" : $"Khớp mặt {verifiedPercent}%")
                : "Chế độ dự phòng (tắt Face AI)";
            string checkOutMsg = $"{lockedNv.HoTen} tan {savedRecord.TenCa} lúc {checkOutTime:HH:mm} ({checkOutEval} • {faceSummary} • {durText} • {savedRecord.LuongCa:N0} đ).";
            await _notifications.SaveAsync("Admin", "Chấm công ca làm", checkOutMsg, "Info", "staff");
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = lockedNv.MaNV,
                HoTen = lockedNv.HoTen,
                TrangThai = lockedNv.TrangThai,
                IsOnline = isOnline,
                IsInShift = stillInShift,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(lockedNv.TrangThai, isOnline, stillInShift),
                HasRegisteredFace = faceEnabled ? true : null,
                EventMessage = checkOutMsg,
                Timestamp = checkOutTime
            }, ct);

            Console.WriteLine($"[SHIFT] NV #{lockedNv.MaNV} check-out {savedRecord.TenCa} luc {checkOutTime:HH:mm} - {checkOutEval} - {faceSummary} - {durText} - {savedRecord.LuongCa:N0}d");

            string outReplyMsg = faceEnabled
                ? $"Xác thực khuôn mặt thành công ({verifiedPercent}%) • Đã tan {savedRecord.TenCa} lúc {checkOutTime:HH:mm} ({checkOutEval}) • Thực làm: {durText} • Lương: {savedRecord.LuongCa:N0} đ."
                : $"Đã tan {savedRecord.TenCa} (chế độ dự phòng tắt Face AI) lúc {checkOutTime:HH:mm} ({checkOutEval}) • Thực làm: {durText} • Lương: {savedRecord.LuongCa:N0} đ.";

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(savedRecord, includePhotos: false),
                outReplyMsg));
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
                    HasCheckOutPhoto = c.AnhCheckOut != null && c.AnhCheckOut.Length > 0,
                    DoTuongDongCheckIn = c.DoTuongDongCheckIn,
                    DoTuongDongCheckOut = c.DoTuongDongCheckOut,
                    TrangThaiXacThucCheckIn = c.TrangThaiXacThucCheckIn,
                    TrangThaiXacThucCheckOut = c.TrangThaiXacThucCheckOut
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
