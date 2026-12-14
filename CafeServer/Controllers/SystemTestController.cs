using CafeServer.Data;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class SystemTestController : ControllerBase
    {
        private readonly CafeDbContext _db;

        public SystemTestController(CafeDbContext db)
        {
            _db = db;
        }

        [HttpGet("ping-db")]
        [AllowAnonymous]
        public async Task<IActionResult> PingDb()
        {
            var canConnect = await _db.Database.CanConnectAsync();
            if (!canConnect)
                return StatusCode(500, ApiResponse<string>.Fail("Không thể kết nối SQL Server!"));

            var stats = new
            {
                Database = "CafeManagementDB",
                DotNetVersion = Environment.Version.ToString(),
                SoBan = await _db.Bans.CountAsync(),
                SoMonAn = await _db.MonAns.CountAsync(),
                SoNguyenLieu = await _db.NguyenLieus.CountAsync(),
                SoNhanVien = await _db.NhanViens.CountAsync(),
                SoKhachHang = await _db.KhachHangs.CountAsync(),
                ServerTime = DateTime.Now
            };

            return Ok(ApiResponse<object>.Ok(stats, "Kết nối SQL Server thành công!"));
        }

        [HttpGet("tables")]
        public async Task<IActionResult> GetTables()
        {
            var tables = await _db.Bans
                .Select(b => new TableDto { MaBan = b.MaBan, TenBan = b.TenBan, TrangThai = b.TrangThai })
                .ToListAsync();

            return Ok(ApiResponse<List<TableDto>>.Ok(tables));
        }

        [HttpGet("menu")]
        public async Task<IActionResult> GetMenu()
        {
            var menu = await _db.MonAns
                .Include(m => m.DanhMuc)
                .Select(m => new MenuItemDto
                {
                    MaMon = m.MaMon,
                    TenMon = m.TenMon,
                    DonGia = m.DonGia,
                    MaDM = m.MaDM,
                    TenDM = m.DanhMuc != null ? m.DanhMuc.TenDM : "",
                    HinhAnh = m.HinhAnh,
                    TrangThai = m.TrangThai
                })
                .ToListAsync();

            return Ok(ApiResponse<List<MenuItemDto>>.Ok(menu));
        }
    }
}
