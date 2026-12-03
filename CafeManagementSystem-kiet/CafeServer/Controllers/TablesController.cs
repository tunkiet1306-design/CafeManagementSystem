using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TablesController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;

        public TablesController(CafeDbContext db, IHubContext<CafeHub> hub)
        {
            _db = db;
            _hub = hub;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var tables = await _db.Bans
                .OrderBy(b => b.MaBan)
                .Select(b => new TableDto
                {
                    MaBan = b.MaBan,
                    TenBan = b.TenBan,
                    TrangThai = b.TrangThai
                })
                .ToListAsync();

            return Ok(ApiResponse<List<TableDto>>.Ok(tables));
        }

        // UC05: Chọn bàn với Row-Level Lock chống xung đột dữ liệu
        [HttpPost("select")]
        public async Task<IActionResult> SelectTable([FromBody] SelectTableRequest req)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                // Khóa độc quyền đúng dòng bản ghi của MaBan trong SQL Server
                var table = await _db.Bans
                    .FromSqlRaw("SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {0}", req.MaBan)
                    .FirstOrDefaultAsync();

                if (table == null)
                {
                    await tx.RollbackAsync();
                    return NotFound(ApiResponse<TableDto>.Fail("Không tìm thấy bàn này."));
                }

                if (table.TrangThai != TableStatus.Trong)
                {
                    await tx.RollbackAsync();
                    return Conflict(ApiResponse<TableDto>.Fail($"{table.TenBan} vừa có khách hàng khác chọn (Xung đột dữ liệu). Vui lòng chọn bàn trống khác!"));
                }

                table.TrangThai = TableStatus.DangPhucVu;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                var evt = new TableStatusChangedEvent
                {
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    TrangThai = table.TrangThai
                };

                // Phát tín hiệu đồng bộ màu bàn tới tất cả Client 1 & Client 2
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, evt);

                return Ok(ApiResponse<TableDto>.Ok(new TableDto
                {
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    TrangThai = table.TrangThai
                }, $"Bạn đã chọn {table.TenBan} thành công!"));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return StatusCode(500, ApiResponse<TableDto>.Fail($"Lỗi xử lý chọn bàn: {ex.Message}"));
            }
        }

        // Khách rời bàn (chỉ cho phép khi bàn không có đơn đang xử lý/chưa thanh toán)
        [HttpPost("release/{maBan}")]
        public async Task<IActionResult> ReleaseTable(int maBan)
        {
            var table = await _db.Bans.FindAsync(maBan);
            if (table == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn."));

            bool hasActiveOrders = await _db.HoaDons.AnyAsync(h =>
                h.MaBan == maBan &&
                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                h.TrangThaiDon != OrderStatus.DaHuy);

            if (hasActiveOrders)
                return BadRequest(ApiResponse<string>.Fail("Bàn đang có đơn hàng chưa thanh toán, không thể rời bàn lúc này."));

            table.TrangThai = TableStatus.Trong;
            await _db.SaveChangesAsync();

            await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
            {
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                TrangThai = table.TrangThai
            });

            return Ok(ApiResponse<string>.Ok("OK", $"Đã giải phóng {table.TenBan}."));
        }

        // Khách bấm Yêu cầu thanh toán tại bàn -> Chuyển bàn sang màu Vàng & báo Quầy
        [HttpPost("request-payment/{maBan}")]
        public async Task<IActionResult> RequestPayment(int maBan)
        {
            var table = await _db.Bans.FindAsync(maBan);
            if (table == null)
                return NotFound(ApiResponse<string>.Fail("Không tìm thấy bàn."));

            bool hasOrder = await _db.HoaDons.AnyAsync(h =>
                h.MaBan == maBan &&
                h.TrangThaiDon != OrderStatus.DaThanhToan &&
                h.TrangThaiDon != OrderStatus.DaHuy);

            if (!hasOrder)
                return BadRequest(ApiResponse<string>.Fail("Bàn hiện chưa có đơn hàng nào cần thanh toán."));

            table.TrangThai = TableStatus.ChoThanhToan;

            var reqSupport = new YeuCauHoTro
            {
                MaBan = maBan,
                NoiDungYeuCau = "Yêu cầu thanh toán tại bàn",
                ThoiGianGui = DateTime.Now,
                TrangThai = "ChoXuLy"
            };
            _db.YeuCauHoTros.Add(reqSupport);
            await _db.SaveChangesAsync();

            await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
            {
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                TrangThai = table.TrangThai
            });

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.NotifySupportRequest, new SupportRequestDto
            {
                MaYC = reqSupport.MaYC,
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                NoiDungYeuCau = reqSupport.NoiDungYeuCau,
                ThoiGianGui = reqSupport.ThoiGianGui,
                TrangThai = reqSupport.TrangThai
            });

            return Ok(ApiResponse<string>.Ok("OK", "Đã gửi yêu cầu thanh toán xuống quầy thu ngân. Nhân viên sẽ hỗ trợ ngay!"));
        }
    }
}