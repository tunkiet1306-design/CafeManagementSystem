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
    [Authorize]
    [Route("api/[controller]")]
    public class SupportController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly TableSessionRegistry _tableSessions;

        public SupportController(CafeDbContext db, IHubContext<CafeHub> hub, TableSessionRegistry tableSessions)
        {
            _db = db;
            _hub = hub;
            _tableSessions = tableSessions;
        }

        // UC11: Lấy danh sách yêu cầu hỗ trợ cho màn hình Quầy Quản lý (Client 2)
        [HttpGet("list")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> GetList([FromQuery] bool onlyPending = true)
        {
            var query = _db.YeuCauHoTros
                .Include(y => y.Ban)
                .AsQueryable();

            if (onlyPending)
                query = query.Where(y => y.TrangThai == "ChoXuLy");

            var list = await query
                .OrderBy(y => y.TrangThai == "ChoXuLy" ? 0 : 1)
                .ThenByDescending(y => y.ThoiGianGui)
                .Take(100)
                .Select(y => new SupportRequestDto
                {
                    MaYC = y.MaYC,
                    MaBan = y.MaBan,
                    TenBan = y.Ban != null ? y.Ban.TenBan : $"Bàn {y.MaBan}",
                    NoiDungYeuCau = y.NoiDungYeuCau,
                    ThoiGianGui = y.ThoiGianGui,
                    TrangThai = y.TrangThai
                })
                .ToListAsync();

            return Ok(ApiResponse<List<SupportRequestDto>>.Ok(list));
        }

        [HttpPost("request")]
        public async Task<IActionResult> CreateRequest([FromBody] SupportRequestCreateDto req)
        {
            if (string.IsNullOrWhiteSpace(req.NoiDungYeuCau))
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Vui lòng chọn hoặc nhập nội dung cần hỗ trợ."));
            if (req.NoiDungYeuCau.Trim().Length > 250)
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Nội dung yêu cầu hỗ trợ tối đa 250 ký tự."));

            var table = await _db.Bans.FindAsync(req.MaBan);
            if (table == null)
                return NotFound(ApiResponse<SupportRequestDto>.Fail("Không tìm thấy bàn."));

            if (!CallerClaimsHelper.IsStaff(User))
            {
                int? callerId = CallerClaimsHelper.GetUserId(User);
                if (callerId == null || !await _tableSessions.IsTableOwnedByCustomerAsync(_db, req.MaBan, callerId.Value))
                    return StatusCode(403, ApiResponse<SupportRequestDto>.Fail("Bạn không có quyền gửi yêu cầu hỗ trợ cho bàn này."));
            }

            // Ngoại lệ UC07/UC09: Kiểm tra trùng lặp đang chờ xử lý trong vòng 1 phút qua
            var oneMinuteAgo = DateTime.Now.AddMinutes(-1);
            bool recentDuplicate = await _db.YeuCauHoTros.AnyAsync(y =>
                y.MaBan == req.MaBan &&
                y.TrangThai == "ChoXuLy" &&
                y.ThoiGianGui >= oneMinuteAgo);

            if (recentDuplicate)
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Yêu cầu hỗ trợ trước đó của bàn đang được nhân viên xử lý, vui lòng đợi trong 1 phút!"));

            var entity = new YeuCauHoTro
            {
                MaBan = req.MaBan,
                NoiDungYeuCau = req.NoiDungYeuCau.Trim(),
                ThoiGianGui = DateTime.Now,
                TrangThai = "ChoXuLy"
            };

            _db.YeuCauHoTros.Add(entity);
            await _db.SaveChangesAsync();

            var dto = new SupportRequestDto
            {
                MaYC = entity.MaYC,
                MaBan = entity.MaBan,
                TenBan = table.TenBan,
                NoiDungYeuCau = entity.NoiDungYeuCau,
                ThoiGianGui = entity.ThoiGianGui,
                TrangThai = entity.TrangThai
            };

            await _hub.Clients.Group(SignalREvents.GroupQuanLy)
                .SendAsync(SignalREvents.NotifySupportRequest, dto);

            return Ok(ApiResponse<SupportRequestDto>.Ok(dto, "Đã gửi yêu cầu hỗ trợ tới quầy. Nhân viên sẽ ra ngay!"));
        }

        // UC11: Quản lý nhấn Hoàn tất xử lý -> Đổi DaXuLy và tắt cảnh báo nhấp nháy
        [HttpPost("{maYC}/resolve")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> ResolveRequest(int maYC)
        {
            var entity = await _db.YeuCauHoTros.Include(y => y.Ban).FirstOrDefaultAsync(y => y.MaYC == maYC);
            if (entity == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy yêu cầu hỗ trợ."));

            entity.TrangThai = "DaXuLy";
            await _db.SaveChangesAsync();

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.SupportRequestResolved, new SupportResolvedEvent
            {
                MaYC = entity.MaYC,
                MaBan = entity.MaBan,
                TenBan = entity.Ban?.TenBan ?? $"Bàn {entity.MaBan}"
            });

            return Ok(ApiResponse<string>.Ok("OK", $"Đã đánh dấu hoàn tất yêu cầu hỗ trợ #{maYC} ({entity.Ban?.TenBan})."));
        }
    }
}
