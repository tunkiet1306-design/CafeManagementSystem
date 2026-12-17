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
        private readonly NotificationStoreService _notifications;

        public SupportController(
            CafeDbContext db,
            IHubContext<CafeHub> hub,
            TableSessionRegistry tableSessions,
            NotificationStoreService notifications)
        {
            _db = db;
            _hub = hub;
            _tableSessions = tableSessions;
            _notifications = notifications;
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
            var items = new List<string>();
            if (req.DanhSachYeuCau != null)
            {
                foreach (var entry in req.DanhSachYeuCau)
                {
                    string cleaned = (entry ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(cleaned) && !items.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
                        items.Add(cleaned);
                }
            }

            string rawText = (req.NoiDungYeuCau ?? string.Empty).Trim();
            if (items.Count == 0 && !string.IsNullOrEmpty(rawText))
                items.Add(rawText);

            string finalContent = string.Join(" • ", items);
            if (string.IsNullOrWhiteSpace(finalContent))
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Vui lòng chọn ít nhất một yêu cầu hoặc nhập nội dung cần hỗ trợ."));
            if (finalContent.Length > 450)
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Nội dung yêu cầu hỗ trợ tối đa 450 ký tự."));

            var table = await _db.Bans.FindAsync(req.MaBan);
            if (table == null)
                return NotFound(ApiResponse<SupportRequestDto>.Fail("Không tìm thấy bàn."));

            if (!CallerClaimsHelper.IsStaff(User))
            {
                int? callerId = CallerClaimsHelper.GetUserId(User);
                if (callerId == null || !await _tableSessions.IsTableOwnedByCustomerAsync(_db, req.MaBan, callerId.Value))
                    return StatusCode(403, ApiResponse<SupportRequestDto>.Fail("Bạn không có quyền gửi yêu cầu hỗ trợ cho bàn này."));
            }

            // Chống spam lặp lại cùng nội dung trong 1 phút hoặc gửi liên tiếp trong 10 giây
            var oneMinuteAgo = DateTime.Now.AddMinutes(-1);
            var tenSecondsAgo = DateTime.Now.AddSeconds(-10);
            bool exactDuplicate = await _db.YeuCauHoTros.AnyAsync(y =>
                y.MaBan == req.MaBan &&
                y.TrangThai == "ChoXuLy" &&
                y.ThoiGianGui >= oneMinuteAgo &&
                y.NoiDungYeuCau == finalContent);

            if (exactDuplicate)
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Yêu cầu hỗ trợ này vừa được gửi và đang chờ nhân viên xử lý, vui lòng đợi trong giây lát!"));

            bool tooFast = await _db.YeuCauHoTros.AnyAsync(y =>
                y.MaBan == req.MaBan &&
                y.TrangThai == "ChoXuLy" &&
                y.ThoiGianGui >= tenSecondsAgo);

            if (tooFast)
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Bạn vừa gửi yêu cầu hỗ trợ, vui lòng chờ 10 giây trước khi gửi thêm!"));

            var entity = new YeuCauHoTro
            {
                MaBan = req.MaBan,
                NoiDungYeuCau = finalContent,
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

            await _notifications.SaveAsync(
                SignalREvents.GroupQuanLy,
                $"Hỗ trợ {table.TenBan}",
                entity.NoiDungYeuCau,
                "Warning",
                "support");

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

            var resolvedEvt = new SupportResolvedEvent
            {
                MaYC = entity.MaYC,
                MaBan = entity.MaBan,
                TenBan = entity.Ban?.TenBan ?? $"Bàn {entity.MaBan}"
            };
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.SupportRequestResolved, resolvedEvt);
            await _hub.Clients.Group(SignalREvents.TableGroup(entity.MaBan)).SendAsync(SignalREvents.SupportRequestResolved, resolvedEvt);

            return Ok(ApiResponse<string>.Ok("OK", $"Đã đánh dấu hoàn tất yêu cầu hỗ trợ #{maYC} ({entity.Ban?.TenBan})."));
        }
    }
}
