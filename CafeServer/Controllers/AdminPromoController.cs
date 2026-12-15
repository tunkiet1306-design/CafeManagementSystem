using CafeServer.Data;
using CafeServer.Models;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize(Roles = "1")]
    [Route("api/admin/promos")]
    public class AdminPromoController : ControllerBase
    {
        private readonly CafeDbContext _db;

        public AdminPromoController(CafeDbContext db)
        {
            _db = db;
        }

        private static PromoDto ToDto(KhuyenMai km) => new()
        {
            MaKM = km.MaKM,
            TenKM = km.TenKM,
            PhanTramGiam = km.PhanTramGiam,
            DonToiThieu = km.DonToiThieu,
            SoLuongConLai = km.SoLuongConLai,
            NgayBatDau = km.NgayBatDau,
            NgayKetThuc = km.NgayKetThuc
        };

        [HttpGet]
        public async Task<IActionResult> GetAll([FromQuery] string? keyword)
        {
            var query = _db.KhuyenMais.AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(k => k.MaKM.Contains(kw) || k.TenKM.Contains(kw));
            }

            var list = await query
                .OrderByDescending(k => k.NgayBatDau)
                .ThenBy(k => k.MaKM)
                .Select(k => new PromoDto
                {
                    MaKM = k.MaKM,
                    TenKM = k.TenKM,
                    PhanTramGiam = k.PhanTramGiam,
                    DonToiThieu = k.DonToiThieu,
                    SoLuongConLai = k.SoLuongConLai,
                    NgayBatDau = k.NgayBatDau,
                    NgayKetThuc = k.NgayKetThuc
                })
                .ToListAsync();

            return Ok(ApiResponse<List<PromoDto>>.Ok(list));
        }

        [HttpPost]
        public async Task<IActionResult> CreatePromo([FromBody] UpsertPromoRequest req)
        {
            string code = (req.MaKM ?? string.Empty).Trim().ToUpperInvariant();
            string name = req.TenKM?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(code) || code.Length > 20)
                return BadRequest(ApiResponse<PromoDto>.Fail("Mã khuyến mãi không được để trống và tối đa 20 ký tự."));

            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<PromoDto>.Fail("Tên chương trình khuyến mãi không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<PromoDto>.Fail("Tên chương trình khuyến mãi tối đa 100 ký tự."));

            if (req.PhanTramGiam is < 1 or > 100)
                return BadRequest(ApiResponse<PromoDto>.Fail("Phần trăm giảm giá phải từ 1% đến 100%."));

            if (req.DonToiThieu < 0 || req.SoLuongConLai < 0)
                return BadRequest(ApiResponse<PromoDto>.Fail("Đơn tối thiểu và số lượt còn lại không được âm."));

            if (req.NgayKetThuc.Date < req.NgayBatDau.Date)
                return BadRequest(ApiResponse<PromoDto>.Fail("Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu."));

            bool exists = await _db.KhuyenMais.AnyAsync(k => k.MaKM == code);
            if (exists)
                return Conflict(ApiResponse<PromoDto>.Fail($"Mã voucher '{code}' đã tồn tại."));

            var entity = new KhuyenMai
            {
                MaKM = code,
                TenKM = name,
                PhanTramGiam = req.PhanTramGiam,
                DonToiThieu = req.DonToiThieu,
                SoLuongConLai = req.SoLuongConLai,
                NgayBatDau = req.NgayBatDau.Date,
                NgayKetThuc = req.NgayKetThuc.Date.AddDays(1).AddSeconds(-1)
            };

            _db.KhuyenMais.Add(entity);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<PromoDto>.Ok(ToDto(entity), $"Đã tạo mã khuyến mãi '{entity.MaKM}'."));
        }

        [HttpPut("{maKM}")]
        public async Task<IActionResult> UpdatePromo(string maKM, [FromBody] UpsertPromoRequest req)
        {
            string code = maKM.Trim().ToUpperInvariant();
            var entity = await _db.KhuyenMais.FindAsync(code);
            if (entity == null)
                return NotFound(ApiResponse<PromoDto>.Fail($"Không tìm thấy mã khuyến mãi '{code}'."));

            string name = req.TenKM?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<PromoDto>.Fail("Tên chương trình khuyến mãi không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<PromoDto>.Fail("Tên chương trình khuyến mãi tối đa 100 ký tự."));

            if (req.PhanTramGiam is < 1 or > 100)
                return BadRequest(ApiResponse<PromoDto>.Fail("Phần trăm giảm giá phải từ 1% đến 100%."));

            if (req.DonToiThieu < 0 || req.SoLuongConLai < 0)
                return BadRequest(ApiResponse<PromoDto>.Fail("Đơn tối thiểu và số lượt còn lại không được âm."));

            if (req.NgayKetThuc.Date < req.NgayBatDau.Date)
                return BadRequest(ApiResponse<PromoDto>.Fail("Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu."));

            entity.TenKM = name;
            entity.PhanTramGiam = req.PhanTramGiam;
            entity.DonToiThieu = req.DonToiThieu;
            entity.SoLuongConLai = req.SoLuongConLai;
            entity.NgayBatDau = req.NgayBatDau.Date;
            entity.NgayKetThuc = req.NgayKetThuc.Date.AddDays(1).AddSeconds(-1);

            await _db.SaveChangesAsync();
            return Ok(ApiResponse<PromoDto>.Ok(ToDto(entity), $"Đã cập nhật mã khuyến mãi '{entity.MaKM}'."));
        }

        [HttpDelete("{maKM}")]
        public async Task<IActionResult> DeletePromo(string maKM)
        {
            string code = maKM.Trim().ToUpperInvariant();
            var entity = await _db.KhuyenMais.FindAsync(code);
            if (entity == null)
                return NotFound(ApiResponse<bool>.Fail($"Không tìm thấy mã khuyến mãi '{code}'."));

            bool usedInOrders = await _db.HoaDons.AnyAsync(h => h.MaKM == code);
            if (usedInOrders)
                return Conflict(ApiResponse<bool>.Fail(
                    $"Mã '{code}' đã được áp dụng trên hóa đơn, không thể xóa. Bạn có thể đặt số lượt còn lại về 0 để ngừng phát hành."));

            _db.KhuyenMais.Remove(entity);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<bool>.Ok(true, $"Đã xóa mã khuyến mãi '{code}'."));
        }
    }
}

