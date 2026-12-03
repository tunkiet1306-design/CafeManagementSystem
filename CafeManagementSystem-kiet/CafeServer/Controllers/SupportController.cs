using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SupportController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;

        public SupportController(CafeDbContext db, IHubContext<CafeHub> hub)
        {
            _db = db;
            _hub = hub;
        }

        [HttpPost("request")]
        public async Task<IActionResult> CreateRequest([FromBody] SupportRequestCreateDto req)
        {
            if (string.IsNullOrWhiteSpace(req.NoiDungYeuCau))
                return BadRequest(ApiResponse<SupportRequestDto>.Fail("Vui lòng chọn hoặc nhập nội dung cần hỗ trợ."));

            var table = await _db.Bans.FindAsync(req.MaBan);
            if (table == null)
                return NotFound(ApiResponse<SupportRequestDto>.Fail("Không tìm thấy bàn."));

            // Ngoại lệ UC09: Kiểm tra trùng lặp đang chờ xử lý trong vòng 1 phút qua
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
    }
}