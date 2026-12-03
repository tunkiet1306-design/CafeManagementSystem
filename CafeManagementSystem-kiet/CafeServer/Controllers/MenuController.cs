using CafeServer.Data;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MenuController : ControllerBase
    {
        private readonly CafeDbContext _db;

        public MenuController(CafeDbContext db)
        {
            _db = db;
        }

        [HttpGet("categories")]
        public async Task<IActionResult> GetCategories()
        {
            var list = await _db.DanhMucMons
                .OrderBy(c => c.MaDM)
                .Select(c => new CategoryDto { MaDM = c.MaDM, TenDM = c.TenDM })
                .ToListAsync();

            return Ok(ApiResponse<List<CategoryDto>>.Ok(list));
        }

        [HttpGet("items")]
        public async Task<IActionResult> GetItems([FromQuery] int? categoryId, [FromQuery] string? keyword, [FromQuery] bool includeAll = false)
        {
            var query = _db.MonAns.Include(m => m.DanhMuc).AsQueryable();

            if (!includeAll)
                query = query.Where(m => m.TrangThai == "ConHang");

            if (categoryId.HasValue && categoryId.Value > 0)
                query = query.Where(m => m.MaDM == categoryId.Value);

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(m => m.TenMon.Contains(kw));
            }

            var items = await query
                .OrderBy(m => m.MaDM).ThenBy(m => m.MaMon)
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

            return Ok(ApiResponse<List<MenuItemDto>>.Ok(items));
        }

        [HttpGet("toppings")]
        public async Task<IActionResult> GetToppings()
        {
            var list = await _db.Toppings
                .OrderBy(t => t.MaTopping)
                .Select(t => new ToppingDto
                {
                    MaTopping = t.MaTopping,
                    TenTopping = t.TenTopping,
                    DonGia = t.DonGia
                })
                .ToListAsync();

            return Ok(ApiResponse<List<ToppingDto>>.Ok(list));
        }
    }
}