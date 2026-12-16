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
    [Authorize(Roles = "1,2,3")]
    [Route("api/shifts")]
    public class ShiftsController : ControllerBase
    {
        private const int MaxBase64PhotoLength = 600_000; // ~450KB ảnh JPEG nén

        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly StaffPresenceRegistry _presence;

        public ShiftsController(CafeDbContext db, IHubContext<CafeHub> hub, StaffPresenceRegistry presence)
        {
            _db = db;
            _hub = hub;
            _presence = presence;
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

            var nv = await _db.NhanViens.FirstOrDefaultAsync(x => x.MaNV == maNV.Value);
            if (nv == null || !nv.TrangThai)
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Tài khoản nhân viên không hợp lệ hoặc đã bị khóa."));

            if (!string.IsNullOrEmpty(req.AnhKhuonMatBase64) && req.AnhKhuonMatBase64.Length > MaxBase64PhotoLength)
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Ảnh khuôn mặt vượt quá dung lượng cho phép."));

            bool hasOpenShift = await _db.ChamCongCas.AnyAsync(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null);
            if (hasOpenShift)
                return Conflict(ApiResponse<ShiftAttendanceDto>.Fail("Bạn đang ở trong một ca làm việc chưa check-out. Vui lòng xác nhận tan ca trước khi vào ca mới."));

            DateTime now = DateTime.Now;
            DateTime today = now.Date;
            var shiftDef = ShiftSchedules.Resolve(string.IsNullOrWhiteSpace(req.TenCa) ? nv.CaLamViec : req.TenCa, now);

            bool duplicateSameShiftToday = await _db.ChamCongCas.AnyAsync(c =>
                c.MaNV == maNV.Value &&
                c.NgayLam == today &&
                c.TenCa == shiftDef.Name);
            if (duplicateSameShiftToday)
                return Conflict(ApiResponse<ShiftAttendanceDto>.Fail($"Bạn đã xác nhận vô {shiftDef.Name} trong ngày hôm nay rồi."));

            DateTime scheduledStart = today.Add(shiftDef.StartTime);
            int lateMinutes = (int)Math.Round((now - scheduledStart).TotalMinutes);

            string checkInEval = lateMinutes switch
            {
                <= -5 => $"Đi sớm {Math.Abs(lateMinutes)} phút",
                <= 5 => "Đúng giờ",
                _ => $"Đi trễ {lateMinutes} phút"
            };

            string? note = string.IsNullOrWhiteSpace(req.GhiChu) ? null : req.GhiChu.Trim();
            if (note?.Length > 280) note = note[..280];

            var record = new ChamCongCa
            {
                MaNV = nv.MaNV,
                NgayLam = today,
                TenCa = shiftDef.Name,
                GioBatDauCa = $"{shiftDef.StartTime.Hours:00}:{shiftDef.StartTime.Minutes:00}",
                GioKetThucCa = $"{shiftDef.EndTime.Hours:00}:{shiftDef.EndTime.Minutes:00}",
                ThoiGianCheckIn = now,
                AnhCheckIn = string.IsNullOrWhiteSpace(req.AnhKhuonMatBase64) ? null : req.AnhKhuonMatBase64,
                TrangThaiCheckIn = checkInEval,
                SoPhutTre = lateMinutes,
                // Lương tính cố định theo ca, KHÔNG phụ thuộc thời gian check-in/out
                LuongCa = nv.LuongTheoCa,
                TienThuong = 0m,
                GhiChuQuanLy = note
            };

            _db.ChamCongCas.Add(record);
            await _db.SaveChangesAsync();
            record.NhanVien = nv;

            bool isOnline = _presence.IsOnline(nv.MaNV);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = nv.MaNV,
                HoTen = nv.HoTen,
                TrangThai = nv.TrangThai,
                IsOnline = isOnline,
                IsInShift = true,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(nv.TrangThai, isOnline, isInShift: true),
                EventMessage = $"{nv.HoTen} xác nhận vô {shiftDef.Name} lúc {now:HH:mm} ({checkInEval}).",
                Timestamp = now
            });

            Console.WriteLine($"[SHIFT] NV #{nv.MaNV} ({nv.HoTen}) check-in {shiftDef.Name} luc {now:HH:mm} - {checkInEval} - Luong ca: {record.LuongCa:N0}d");

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(record, includePhotos: false),
                $"Đã xác nhận vô {shiftDef.Name} lúc {now:HH:mm} ({checkInEval}) • Lương ca: {record.LuongCa:N0} đ."));
        }

        // Xác nhận tan ca (Check-out bằng chụp nhận diện khuôn mặt — không làm thay đổi tiền lương ca)
        [HttpPost("check-out")]
        public async Task<IActionResult> CheckOut([FromBody] ShiftCheckOutRequest req)
        {
            int? maNV = CallerClaimsHelper.GetUserId(User);
            if (maNV == null)
                return Unauthorized(ApiResponse<ShiftAttendanceDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (!string.IsNullOrEmpty(req.AnhKhuonMatBase64) && req.AnhKhuonMatBase64.Length > MaxBase64PhotoLength)
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Ảnh khuôn mặt vượt quá dung lượng cho phép."));

            var query = _db.ChamCongCas.Include(c => c.NhanVien).Where(c => c.MaNV == maNV.Value && c.ThoiGianCheckOut == null);
            var record = req.MaChamCong.HasValue
                ? await query.FirstOrDefaultAsync(c => c.MaChamCong == req.MaChamCong.Value)
                : await query.OrderByDescending(c => c.ThoiGianCheckIn).FirstOrDefaultAsync();

            if (record == null)
                return BadRequest(ApiResponse<ShiftAttendanceDto>.Fail("Không tìm thấy ca làm việc đang mở để xác nhận tan ca."));

            DateTime now = DateTime.Now;
            var shiftDef = ShiftSchedules.Resolve(record.TenCa, record.ThoiGianCheckIn);
            DateTime scheduledEnd = record.NgayLam.Date.Add(shiftDef.EndTime);
            int diffEndMins = (int)Math.Round((now - scheduledEnd).TotalMinutes);

            string checkOutEval = diffEndMins switch
            {
                < -5 => $"Về sớm {Math.Abs(diffEndMins)} phút",
                <= 10 => "Đúng giờ",
                _ => $"Ở lại thêm {diffEndMins} phút"
            };

            record.ThoiGianCheckOut = now;
            record.TrangThaiCheckOut = checkOutEval;
            if (!string.IsNullOrWhiteSpace(req.AnhKhuonMatBase64))
                record.AnhCheckOut = req.AnhKhuonMatBase64;

            if (!string.IsNullOrWhiteSpace(req.GhiChu))
            {
                string extra = req.GhiChu.Trim();
                record.GhiChuQuanLy = string.IsNullOrWhiteSpace(record.GhiChuQuanLy)
                    ? extra
                    : $"{record.GhiChuQuanLy} | Tan ca: {extra}";
                if (record.GhiChuQuanLy.Length > 290)
                    record.GhiChuQuanLy = record.GhiChuQuanLy[..290];
            }

            await _db.SaveChangesAsync();

            bool isOnline = _presence.IsOnline(record.MaNV);
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.StaffStatusChanged, new StaffStatusChangedEvent
            {
                MaNV = record.MaNV,
                HoTen = record.NhanVien?.HoTen ?? $"NV #{record.MaNV}",
                TrangThai = record.NhanVien?.TrangThai ?? true,
                IsOnline = isOnline,
                IsInShift = false,
                ActivityStatusText = StaffPresenceRegistry.ComputeActivityStatus(record.NhanVien?.TrangThai ?? true, isOnline, isInShift: false),
                EventMessage = $"{record.NhanVien?.HoTen ?? $"NV #{record.MaNV}"} xác nhận tan {record.TenCa} lúc {now:HH:mm} ({checkOutEval}).",
                Timestamp = now
            });

            Console.WriteLine($"[SHIFT] NV #{record.MaNV} check-out {record.TenCa} luc {now:HH:mm} - {checkOutEval}");

            return Ok(ApiResponse<ShiftAttendanceDto>.Ok(
                MapDto(record, includePhotos: false),
                $"Đã xác nhận tan {record.TenCa} lúc {now:HH:mm} ({checkOutEval})."));
        }

        // Quản lý xem lịch sử chấm công & đánh giá đi sớm/trễ của nhân viên
        [HttpGet("history")]
        [Authorize(Roles = "1")]
        public async Task<IActionResult> GetHistory([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? maNV)
        {
            DateTime fromDate = (from ?? DateTime.Today.AddDays(-30)).Date;
            DateTime toDate = (to ?? DateTime.Today).Date;
            if (fromDate > toDate)
                return BadRequest(ApiResponse<List<ShiftAttendanceDto>>.Fail("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc."));

            var query = _db.ChamCongCas
                .AsNoTracking()
                .Include(c => c.NhanVien)
                .Where(c => c.NgayLam >= fromDate && c.NgayLam <= toDate);

            if (maNV.HasValue && maNV.Value > 0)
                query = query.Where(c => c.MaNV == maNV.Value);

            var list = await query
                .OrderByDescending(c => c.NgayLam)
                .ThenByDescending(c => c.ThoiGianCheckIn)
                .Take(300)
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
