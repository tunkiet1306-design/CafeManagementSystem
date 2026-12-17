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
    [Authorize(Roles = "1")]
    [Route("api/admin/inventory")]
    public class AdminInventoryController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly NotificationStoreService _notifications;

        public AdminInventoryController(
            CafeDbContext db,
            IHubContext<CafeHub> hub,
            NotificationStoreService notifications)
        {
            _db = db;
            _hub = hub;
            _notifications = notifications;
        }

        [HttpGet("ingredients")]
        public async Task<IActionResult> GetIngredients([FromQuery] string? keyword, [FromQuery] bool onlyLowStock = false)
        {
            var query = _db.NguyenLieus.AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(n => n.TenNL.Contains(kw));
            }

            if (onlyLowStock)
                query = query.Where(n => n.SoLuongTon <= n.MucToiThieu);

            var list = await query
                .OrderBy(n => n.SoLuongTon <= n.MucToiThieu ? 0 : 1)
                .ThenBy(n => n.TenNL)
                .Select(n => new IngredientDto
                {
                    MaNL = n.MaNL,
                    TenNL = n.TenNL,
                    DonViTinh = n.DonViTinh,
                    SoLuongTon = n.SoLuongTon,
                    MucToiThieu = n.MucToiThieu,
                    IsLowStock = n.SoLuongTon <= n.MucToiThieu
                })
                .ToListAsync();

            return Ok(ApiResponse<List<IngredientDto>>.Ok(list));
        }

        [HttpPost("ingredients")]
        public async Task<IActionResult> CreateIngredient([FromBody] UpsertIngredientRequest req)
        {
            string name = req.TenNL?.Trim() ?? string.Empty;
            string unit = req.DonViTinh?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit))
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu và đơn vị tính không được để trống."));
            if (name.Length > 100 || unit.Length > 20)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu tối đa 100 ký tự và đơn vị tính tối đa 20 ký tự."));

            if (req.SoLuongTon < 0 || req.MucToiThieu < 0)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Số lượng tồn và mức tối thiểu không được âm."));

            bool exists = await _db.NguyenLieus.AnyAsync(n => n.TenNL.ToLower() == name.ToLower());
            if (exists)
                return Conflict(ApiResponse<IngredientDto>.Fail($"Nguyên liệu '{name}' đã tồn tại."));

            var entity = new NguyenLieu
            {
                TenNL = name,
                DonViTinh = unit,
                SoLuongTon = req.SoLuongTon,
                MucToiThieu = req.MucToiThieu
            };

            _db.NguyenLieus.Add(entity);
            await _db.SaveChangesAsync();

            var dto = ToIngredientDto(entity);
            if (dto.IsLowStock)
                await NotifyLowStockAsync(entity);

            return Ok(ApiResponse<IngredientDto>.Ok(dto, "Thêm nguyên liệu thành công."));
        }

        [HttpPut("ingredients/{maNL}")]
        public async Task<IActionResult> UpdateIngredient(int maNL, [FromBody] UpsertIngredientRequest req)
        {
            var entity = await _db.NguyenLieus.FindAsync(maNL);
            if (entity == null)
                return NotFound(ApiResponse<IngredientDto>.Fail("Không tìm thấy nguyên liệu."));

            string name = req.TenNL?.Trim() ?? string.Empty;
            string unit = req.DonViTinh?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit))
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu và đơn vị tính không được để trống."));
            if (name.Length > 100 || unit.Length > 20)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu tối đa 100 ký tự và đơn vị tính tối đa 20 ký tự."));

            if (req.SoLuongTon < 0 || req.MucToiThieu < 0)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Số lượng tồn và mức tối thiểu không được âm."));

            bool duplicate = await _db.NguyenLieus.AnyAsync(n => n.MaNL != maNL && n.TenNL.ToLower() == name.ToLower());
            if (duplicate)
                return Conflict(ApiResponse<IngredientDto>.Fail($"Nguyên liệu '{name}' đã tồn tại."));

            entity.TenNL = name;
            entity.DonViTinh = unit;
            entity.SoLuongTon = req.SoLuongTon;
            entity.MucToiThieu = req.MucToiThieu;

            await _db.SaveChangesAsync();

            var dto = ToIngredientDto(entity);
            if (dto.IsLowStock)
                await NotifyLowStockAsync(entity);

            return Ok(ApiResponse<IngredientDto>.Ok(dto, "Cập nhật nguyên liệu thành công."));
        }

        [HttpDelete("ingredients/{maNL}")]
        public async Task<IActionResult> DeleteIngredient(int maNL)
        {
            var entity = await _db.NguyenLieus.FindAsync(maNL);
            if (entity == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy nguyên liệu."));

            bool inRecipe = await _db.CongThucDinhLuongs.AnyAsync(r => r.MaNL == maNL)
                         || await _db.NguyenLieuToppings.AnyAsync(r => r.MaNL == maNL);
            if (inRecipe)
                return Conflict(ApiResponse<bool>.Fail("Nguyên liệu đang được dùng trong công thức món/topping, không thể xóa."));

            bool inSlips = await _db.PhieuKhos.AnyAsync(p => p.MaNL == maNL);
            if (inSlips)
                return Conflict(ApiResponse<bool>.Fail("Nguyên liệu đã có lịch sử phiếu nhập/xuất kho, không thể xóa."));

            _db.NguyenLieus.Remove(entity);
            await _db.SaveChangesAsync();

            return Ok(ApiResponse<bool>.Ok(true, "Đã xóa nguyên liệu."));
        }

        [HttpGet("slips")]
        public async Task<IActionResult> GetStockSlips([FromQuery] int? maNL, [FromQuery] string? loaiPhieu)
        {
            var query = from p in _db.PhieuKhos
                        join nl in _db.NguyenLieus on p.MaNL equals nl.MaNL
                        join nv in _db.NhanViens on p.MaNV equals nv.MaNV
                        select new StockSlipDto
                        {
                            MaPhieu = p.MaPhieu,
                            NgayLap = p.NgayLap,
                            LoaiPhieu = p.LoaiPhieu,
                            SoLuong = p.SoLuong,
                            GhiChu = p.GhiChu,
                            MaNV = p.MaNV,
                            TenNV = nv.HoTen,
                            MaNL = p.MaNL,
                            TenNL = nl.TenNL,
                            DonViTinh = nl.DonViTinh
                        };

            if (maNL.HasValue && maNL.Value > 0)
                query = query.Where(s => s.MaNL == maNL.Value);

            if (!string.IsNullOrWhiteSpace(loaiPhieu) && (loaiPhieu == "Nhap" || loaiPhieu == "Xuat"))
                query = query.Where(s => s.LoaiPhieu == loaiPhieu);

            var list = await query
                .OrderByDescending(s => s.NgayLap)
                .ThenByDescending(s => s.MaPhieu)
                .ToListAsync();

            return Ok(ApiResponse<List<StockSlipDto>>.Ok(list));
        }

        // UC17: Lập phiếu Nhập / Xuất kho trong Transaction; chặn xuất vượt tồn; bắn LowStockWarning khi <= MucToiThieu
        [HttpPost("slips")]
        public async Task<IActionResult> CreateStockSlip([FromBody] CreateStockSlipRequest req)
        {
            string loai = req.LoaiPhieu?.Trim() ?? string.Empty;
            if (loai != "Nhap" && loai != "Xuat")
                return BadRequest(ApiResponse<StockSlipDto>.Fail("Loại phiếu phải là 'Nhap' hoặc 'Xuat'."));

            if (req.SoLuong <= 0)
                return BadRequest(ApiResponse<StockSlipDto>.Fail("Số lượng nhập/xuất phải lớn hơn 0."));

            var staff = await _db.NhanViens.FindAsync(req.MaNV);
            if (staff == null)
                return BadRequest(ApiResponse<StockSlipDto>.Fail("Không tìm thấy nhân viên lập phiếu."));

            NguyenLieu? ingredient = null;
            PhieuKho? slip = null;
            IActionResult? earlyResult = null;

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                earlyResult = null;
                await using var tx = await _db.Database.BeginTransactionAsync();
                try
                {
                    ingredient = await _db.NguyenLieus
                        .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {req.MaNL}")
                        .FirstOrDefaultAsync();

                    if (ingredient == null)
                    {
                        await tx.RollbackAsync();
                        earlyResult = NotFound(ApiResponse<StockSlipDto>.Fail("Không tìm thấy nguyên liệu."));
                        return;
                    }

                    if (loai == "Xuat" && req.SoLuong > ingredient.SoLuongTon)
                    {
                        await tx.RollbackAsync();
                        earlyResult = Conflict(ApiResponse<StockSlipDto>.Fail(
                            $"Không thể xuất vượt tồn kho! '{ingredient.TenNL}' hiện chỉ còn {ingredient.SoLuongTon:0.##} {ingredient.DonViTinh}."));
                        return;
                    }

                    ingredient.SoLuongTon = loai == "Nhap"
                        ? ingredient.SoLuongTon + req.SoLuong
                        : ingredient.SoLuongTon - req.SoLuong;

                    slip = new PhieuKho
                    {
                        NgayLap = DateTime.Now,
                        LoaiPhieu = loai,
                        SoLuong = req.SoLuong,
                        GhiChu = string.IsNullOrWhiteSpace(req.GhiChu) ? null : req.GhiChu.Trim(),
                        MaNV = req.MaNV,
                        MaNL = req.MaNL
                    };

                    _db.PhieuKhos.Add(slip);
                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            if (earlyResult != null)
                return earlyResult;

            if (ingredient == null || slip == null)
                return StatusCode(500, ApiResponse<StockSlipDto>.Fail("Không thể lập phiếu kho."));

            if (ingredient.SoLuongTon <= ingredient.MucToiThieu)
            {
                await NotifyLowStockAsync(ingredient);
            }

            var dto = new StockSlipDto
            {
                MaPhieu = slip.MaPhieu,
                NgayLap = slip.NgayLap,
                LoaiPhieu = slip.LoaiPhieu,
                SoLuong = slip.SoLuong,
                GhiChu = slip.GhiChu,
                MaNV = slip.MaNV,
                TenNV = staff.HoTen,
                MaNL = ingredient.MaNL,
                TenNL = ingredient.TenNL,
                DonViTinh = ingredient.DonViTinh
            };

            string msg = loai == "Nhap"
                ? $"Đã lập phiếu nhập {req.SoLuong:0.##} {ingredient.DonViTinh} '{ingredient.TenNL}'."
                : $"Đã lập phiếu xuất {req.SoLuong:0.##} {ingredient.DonViTinh} '{ingredient.TenNL}'.";

            if (ingredient.SoLuongTon <= ingredient.MucToiThieu)
                msg += $" Cảnh báo: Tồn kho còn {ingredient.SoLuongTon:0.##} {ingredient.DonViTinh} (<= mức tối thiểu).";

            return Ok(ApiResponse<StockSlipDto>.Ok(dto, msg));
        }

        private static IngredientDto ToIngredientDto(NguyenLieu n) => new()
        {
            MaNL = n.MaNL,
            TenNL = n.TenNL,
            DonViTinh = n.DonViTinh,
            SoLuongTon = n.SoLuongTon,
            MucToiThieu = n.MucToiThieu,
            IsLowStock = n.SoLuongTon <= n.MucToiThieu
        };

        private async Task NotifyLowStockAsync(NguyenLieu nl)
        {
            string msg = $"Cảnh báo tồn kho thấp: {nl.TenNL} chỉ còn {nl.SoLuongTon:0.##} {nl.DonViTinh} (ngưỡng tối thiểu {nl.MucToiThieu:0.##} {nl.DonViTinh}).";
            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.LowStockWarning, new LowStockAlertDto
            {
                MaNL = nl.MaNL,
                TenNL = nl.TenNL,
                DonViTinh = nl.DonViTinh,
                SoLuongTon = nl.SoLuongTon,
                MucToiThieu = nl.MucToiThieu,
                Message = msg
            });
            await _notifications.SaveAsync(
                "Admin",
                "Cảnh báo tồn kho thấp",
                msg,
                "Urgent",
                "inventory");
        }
    }
}

