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
    [Route("api/admin/menu")]
    public class AdminMenuController : ControllerBase
    {
        private static readonly HashSet<string> ValidStatuses = new(StringComparer.Ordinal)
        {
            "ConHang", "HetHang", "NgungKinhDoanh"
        };

        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;

        public AdminMenuController(CafeDbContext db, IHubContext<CafeHub> hub)
        {
            _db = db;
            _hub = hub;
        }

        private Task BroadcastRefreshMenuAsync()
            => _hub.Clients.All.SendAsync(SignalREvents.RefreshMenu);

        // ==================== DANH MỤC MÓN ====================

        [HttpGet("categories")]
        public async Task<IActionResult> GetCategories()
        {
            var list = await _db.DanhMucMons
                .OrderBy(c => c.MaDM)
                .Select(c => new CategoryDto { MaDM = c.MaDM, TenDM = c.TenDM })
                .ToListAsync();

            return Ok(ApiResponse<List<CategoryDto>>.Ok(list));
        }

        [HttpPost("categories")]
        public async Task<IActionResult> CreateCategory([FromBody] UpsertCategoryRequest req)
        {
            string name = req.TenDM?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<CategoryDto>.Fail("Tên danh mục không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<CategoryDto>.Fail("Tên danh mục tối đa 100 ký tự."));

            bool exists = await _db.DanhMucMons.AnyAsync(c => c.TenDM.ToLower() == name.ToLower());
            if (exists)
                return Conflict(ApiResponse<CategoryDto>.Fail($"Danh mục '{name}' đã tồn tại."));

            var entity = new DanhMucMon { TenDM = name };
            _db.DanhMucMons.Add(entity);
            await _db.SaveChangesAsync();
            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<CategoryDto>.Ok(
                new CategoryDto { MaDM = entity.MaDM, TenDM = entity.TenDM },
                "Thêm danh mục thành công."));
        }

        [HttpPut("categories/{maDM}")]
        public async Task<IActionResult> UpdateCategory(int maDM, [FromBody] UpsertCategoryRequest req)
        {
            var entity = await _db.DanhMucMons.FindAsync(maDM);
            if (entity == null)
                return NotFound(ApiResponse<CategoryDto>.Fail("Không tìm thấy danh mục."));

            string name = req.TenDM?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<CategoryDto>.Fail("Tên danh mục không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<CategoryDto>.Fail("Tên danh mục tối đa 100 ký tự."));

            bool duplicate = await _db.DanhMucMons.AnyAsync(c => c.MaDM != maDM && c.TenDM.ToLower() == name.ToLower());
            if (duplicate)
                return Conflict(ApiResponse<CategoryDto>.Fail($"Danh mục '{name}' đã tồn tại."));

            entity.TenDM = name;
            await _db.SaveChangesAsync();
            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<CategoryDto>.Ok(
                new CategoryDto { MaDM = entity.MaDM, TenDM = entity.TenDM },
                "Cập nhật danh mục thành công."));
        }

        [HttpDelete("categories/{maDM}")]
        public async Task<IActionResult> DeleteCategory(int maDM)
        {
            var entity = await _db.DanhMucMons.FindAsync(maDM);
            if (entity == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy danh mục."));

            bool hasItems = await _db.MonAns.AnyAsync(m => m.MaDM == maDM);
            if (hasItems)
                return Conflict(ApiResponse<bool>.Fail("Không thể xóa danh mục đang chứa món ăn. Hãy chuyển hoặc xóa món trước."));

            _db.DanhMucMons.Remove(entity);
            await _db.SaveChangesAsync();
            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<bool>.Ok(true, "Đã xóa danh mục."));
        }

        // ==================== MÓN ĂN / THỨC UỐNG ====================

        [HttpGet("items")]
        public async Task<IActionResult> GetItems([FromQuery] int? categoryId, [FromQuery] string? keyword)
        {
            var query = _db.MonAns.Include(m => m.DanhMuc).AsQueryable();

            if (categoryId.HasValue && categoryId.Value > 0)
                query = query.Where(m => m.MaDM == categoryId.Value);

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(m => m.TenMon.Contains(kw));
            }

            var items = await query
                .OrderBy(m => m.MaDM)
                .ThenBy(m => m.MaMon)
                .Select(m => new MenuItemDto
                {
                    MaMon = m.MaMon,
                    TenMon = m.TenMon,
                    DonGia = m.DonGia,
                    MaDM = m.MaDM,
                    TenDM = m.DanhMuc != null ? m.DanhMuc.TenDM : string.Empty,
                    HinhAnh = m.HinhAnh,
                    TrangThai = m.TrangThai
                })
                .ToListAsync();

            return Ok(ApiResponse<List<MenuItemDto>>.Ok(items));
        }

        [HttpPost("items")]
        public async Task<IActionResult> CreateItem([FromBody] UpsertMenuItemRequest req)
        {
            string name = req.TenMon?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Tên món không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Tên món tối đa 100 ký tự."));
            if (!string.IsNullOrWhiteSpace(req.HinhAnh) && req.HinhAnh.Trim().Length > 255)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Đường dẫn ảnh tối đa 255 ký tự."));

            if (req.DonGia <= 0)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Đơn giá món phải lớn hơn 0."));

            bool nameExists = await _db.MonAns.AnyAsync(m => m.TenMon.ToLower() == name.ToLower());
            if (nameExists)
                return Conflict(ApiResponse<MenuItemDto>.Fail($"Tên món '{name}' đã tồn tại trong thực đơn."));

            var category = await _db.DanhMucMons.FindAsync(req.MaDM);
            if (category == null)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Danh mục được chọn không tồn tại."));

            string status = string.IsNullOrWhiteSpace(req.TrangThai) ? "ConHang" : req.TrangThai.Trim();
            if (!ValidStatuses.Contains(status))
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Trạng thái món phải là ConHang, HetHang hoặc NgungKinhDoanh."));

            var entity = new MonAn
            {
                TenMon = name,
                DonGia = req.DonGia,
                MaDM = req.MaDM,
                HinhAnh = string.IsNullOrWhiteSpace(req.HinhAnh) ? null : req.HinhAnh.Trim(),
                TrangThai = status
            };

            _db.MonAns.Add(entity);
            await _db.SaveChangesAsync();
            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<MenuItemDto>.Ok(new MenuItemDto
            {
                MaMon = entity.MaMon,
                TenMon = entity.TenMon,
                DonGia = entity.DonGia,
                MaDM = entity.MaDM,
                TenDM = category.TenDM,
                HinhAnh = entity.HinhAnh,
                TrangThai = entity.TrangThai
            }, "Thêm món mới thành công."));
        }

        [HttpPut("items/{maMon}")]
        public async Task<IActionResult> UpdateItem(int maMon, [FromBody] UpsertMenuItemRequest req)
        {
            var entity = await _db.MonAns.FindAsync(maMon);
            if (entity == null)
                return NotFound(ApiResponse<MenuItemDto>.Fail("Không tìm thấy món."));

            string name = req.TenMon?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Tên món không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Tên món tối đa 100 ký tự."));
            if (!string.IsNullOrWhiteSpace(req.HinhAnh) && req.HinhAnh.Trim().Length > 255)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Đường dẫn ảnh tối đa 255 ký tự."));

            if (req.DonGia <= 0)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Đơn giá món phải lớn hơn 0."));

            bool nameDuplicate = await _db.MonAns.AnyAsync(m => m.MaMon != maMon && m.TenMon.ToLower() == name.ToLower());
            if (nameDuplicate)
                return Conflict(ApiResponse<MenuItemDto>.Fail($"Tên món '{name}' đã tồn tại trong thực đơn."));

            var category = await _db.DanhMucMons.FindAsync(req.MaDM);
            if (category == null)
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Danh mục được chọn không tồn tại."));

            string status = string.IsNullOrWhiteSpace(req.TrangThai) ? entity.TrangThai : req.TrangThai.Trim();
            if (!ValidStatuses.Contains(status))
                return BadRequest(ApiResponse<MenuItemDto>.Fail("Trạng thái món phải là ConHang, HetHang hoặc NgungKinhDoanh."));

            entity.TenMon = name;
            entity.DonGia = req.DonGia;
            entity.MaDM = req.MaDM;
            entity.HinhAnh = string.IsNullOrWhiteSpace(req.HinhAnh) ? null : req.HinhAnh.Trim();
            entity.TrangThai = status;

            await _db.SaveChangesAsync();
            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<MenuItemDto>.Ok(new MenuItemDto
            {
                MaMon = entity.MaMon,
                TenMon = entity.TenMon,
                DonGia = entity.DonGia,
                MaDM = entity.MaDM,
                TenDM = category.TenDM,
                HinhAnh = entity.HinhAnh,
                TrangThai = entity.TrangThai
            }, "Cập nhật món thành công."));
        }

        // UC16: Soft Delete nếu món đã tồn tại trong CHITIETHOADON, ngược lại xóa vật lý
        [HttpDelete("items/{maMon}")]
        public async Task<IActionResult> DeleteItem(int maMon)
        {
            var entity = await _db.MonAns.FindAsync(maMon);
            if (entity == null)
                return NotFound(ApiResponse<DeleteMenuItemResult>.Fail("Không tìm thấy món cần xóa."));

            bool usedInOrder = await _db.ChiTietHoaDons.AnyAsync(c => c.MaMon == maMon);
            if (usedInOrder)
            {
                entity.TrangThai = "NgungKinhDoanh";
                await _db.SaveChangesAsync();
                await BroadcastRefreshMenuAsync();

                return Ok(ApiResponse<DeleteMenuItemResult>.Ok(
                    new DeleteMenuItemResult { IsSoftDeleted = true, TrangThaiMoi = "NgungKinhDoanh" },
                    $"Món '{entity.TenMon}' đã phát sinh trong hóa đơn nên được chuyển sang 'Ngừng kinh doanh' (Soft Delete)."));
            }

            string deletedName = entity.TenMon;
            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                await using var tx = await _db.Database.BeginTransactionAsync();
                try
                {
                    var recipes = await _db.CongThucDinhLuongs.Where(r => r.MaMon == maMon).ToListAsync();
                    if (recipes.Count > 0)
                        _db.CongThucDinhLuongs.RemoveRange(recipes);

                    var itemToDelete = await _db.MonAns.FindAsync(maMon);
                    if (itemToDelete != null)
                        _db.MonAns.Remove(itemToDelete);

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<DeleteMenuItemResult>.Ok(
                new DeleteMenuItemResult { IsSoftDeleted = false, TrangThaiMoi = "DaXoa" },
                $"Đã xóa vĩnh viễn món '{deletedName}' khỏi thực đơn."));
        }

        // ==================== TOPPING ====================

        [HttpGet("toppings")]
        public async Task<IActionResult> GetToppings()
        {
            var links = await _db.DanhMucToppings.ToListAsync();
            var catMap = links
                .GroupBy(x => x.MaTopping)
                .ToDictionary(g => g.Key, g => g.Select(x => x.MaDM).ToList());

            var raw = await _db.Toppings.OrderBy(t => t.MaTopping).ToListAsync();
            var list = raw.Select(t => new ToppingDto
            {
                MaTopping = t.MaTopping,
                TenTopping = t.TenTopping,
                DonGia = t.DonGia,
                CategoryIds = catMap.GetValueOrDefault(t.MaTopping, new List<int>())
            }).ToList();

            return Ok(ApiResponse<List<ToppingDto>>.Ok(list));
        }

        [HttpPost("toppings")]
        public async Task<IActionResult> CreateTopping([FromBody] UpsertToppingRequest req)
        {
            string name = req.TenTopping?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<ToppingDto>.Fail("Tên topping không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<ToppingDto>.Fail("Tên topping tối đa 100 ký tự."));
            if (name.Contains(',') || name.Contains('|'))
                return BadRequest(ApiResponse<ToppingDto>.Fail("Tên topping không được chứa dấu phẩy (,) hoặc ký tự '|'."));

            if (req.DonGia < 0)
                return BadRequest(ApiResponse<ToppingDto>.Fail("Đơn giá topping không được âm."));

            bool exists = await _db.Toppings.AnyAsync(t => t.TenTopping.ToLower() == name.ToLower());
            if (exists)
                return Conflict(ApiResponse<ToppingDto>.Fail($"Topping '{name}' đã tồn tại."));

            var catIds = req.CategoryIds?.Distinct().ToList() ?? new List<int>();
            if (catIds.Count > 0)
            {
                var validCatCount = await _db.DanhMucMons.CountAsync(d => catIds.Contains(d.MaDM));
                if (validCatCount != catIds.Count)
                    return BadRequest(ApiResponse<ToppingDto>.Fail("Một hoặc nhiều danh mục áp dụng không tồn tại."));
            }

            var entity = new Topping { TenTopping = name, DonGia = req.DonGia };
            _db.Toppings.Add(entity);
            await _db.SaveChangesAsync();

            foreach (int dm in catIds)
                _db.DanhMucToppings.Add(new DanhMucTopping { MaDM = dm, MaTopping = entity.MaTopping });
            if (catIds.Count > 0)
                await _db.SaveChangesAsync();

            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<ToppingDto>.Ok(
                new ToppingDto { MaTopping = entity.MaTopping, TenTopping = entity.TenTopping, DonGia = entity.DonGia, CategoryIds = catIds },
                "Thêm topping thành công."));
        }

        [HttpPut("toppings/{maTopping}")]
        public async Task<IActionResult> UpdateTopping(int maTopping, [FromBody] UpsertToppingRequest req)
        {
            var entity = await _db.Toppings.FindAsync(maTopping);
            if (entity == null)
                return NotFound(ApiResponse<ToppingDto>.Fail("Không tìm thấy topping."));

            string name = req.TenTopping?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(ApiResponse<ToppingDto>.Fail("Tên topping không được để trống."));
            if (name.Length > 100)
                return BadRequest(ApiResponse<ToppingDto>.Fail("Tên topping tối đa 100 ký tự."));
            if (name.Contains(',') || name.Contains('|'))
                return BadRequest(ApiResponse<ToppingDto>.Fail("Tên topping không được chứa dấu phẩy (,) hoặc ký tự '|'."));

            if (req.DonGia < 0)
                return BadRequest(ApiResponse<ToppingDto>.Fail("Đơn giá topping không được âm."));

            bool duplicate = await _db.Toppings.AnyAsync(t => t.MaTopping != maTopping && t.TenTopping.ToLower() == name.ToLower());
            if (duplicate)
                return Conflict(ApiResponse<ToppingDto>.Fail($"Topping '{name}' đã tồn tại."));

            if (!entity.TenTopping.Equals(name, StringComparison.Ordinal))
            {
                var activeNotes = await (
                    from c in _db.ChiTietHoaDons
                    join h in _db.HoaDons on c.MaHD equals h.MaHD
                    where (h.TrangThaiDon == OrderStatus.ChoXacNhan || h.TrangThaiDon == OrderStatus.DangPhaChe)
                          && c.GhiChu != null
                    select c.GhiChu
                ).ToListAsync();

                bool inActiveOrder = activeNotes.Any(g =>
                    OrderIngredientHelper.ExtractStructuredToppingNames(g)
                        .Any(n => n.Equals(entity.TenTopping, StringComparison.OrdinalIgnoreCase)));

                if (inActiveOrder)
                    return Conflict(ApiResponse<ToppingDto>.Fail(
                        $"Topping '{entity.TenTopping}' đang có trong đơn hàng Chờ xác nhận hoặc Đang pha chế, không thể đổi tên lúc này."));
            }

            List<int> catIds;
            if (req.CategoryIds != null)
            {
                catIds = req.CategoryIds.Distinct().ToList();
                if (catIds.Count > 0)
                {
                    var validCatCount = await _db.DanhMucMons.CountAsync(d => catIds.Contains(d.MaDM));
                    if (validCatCount != catIds.Count)
                        return BadRequest(ApiResponse<ToppingDto>.Fail("Một hoặc nhiều danh mục áp dụng không tồn tại."));
                }

                var oldCats = await _db.DanhMucToppings.Where(x => x.MaTopping == maTopping).ToListAsync();
                _db.DanhMucToppings.RemoveRange(oldCats);
                foreach (int dm in catIds)
                    _db.DanhMucToppings.Add(new DanhMucTopping { MaDM = dm, MaTopping = maTopping });
            }
            else
            {
                catIds = await _db.DanhMucToppings.Where(x => x.MaTopping == maTopping).Select(x => x.MaDM).ToListAsync();
            }

            entity.TenTopping = name;
            entity.DonGia = req.DonGia;

            await _db.SaveChangesAsync();
            await BroadcastRefreshMenuAsync();

            return Ok(ApiResponse<ToppingDto>.Ok(
                new ToppingDto { MaTopping = entity.MaTopping, TenTopping = entity.TenTopping, DonGia = entity.DonGia, CategoryIds = catIds },
                "Cập nhật topping thành công."));
        }

        [HttpDelete("toppings/{maTopping}")]
        public async Task<IActionResult> DeleteTopping(int maTopping)
        {
            var entity = await _db.Toppings.FindAsync(maTopping);
            if (entity == null)
                return NotFound(ApiResponse<bool>.Fail("Không tìm thấy topping."));

            var activeNotes = await (
                from c in _db.ChiTietHoaDons
                join h in _db.HoaDons on c.MaHD equals h.MaHD
                where (h.TrangThaiDon == OrderStatus.ChoXacNhan || h.TrangThaiDon == OrderStatus.DangPhaChe)
                      && c.GhiChu != null
                select c.GhiChu
            ).ToListAsync();

            bool inActiveOrder = activeNotes.Any(g =>
                OrderIngredientHelper.ExtractStructuredToppingNames(g)
                    .Any(n => n.Equals(entity.TenTopping, StringComparison.OrdinalIgnoreCase)));

            if (inActiveOrder)
                return Conflict(ApiResponse<bool>.Fail($"Topping '{entity.TenTopping}' đang được dùng trong đơn hàng Chờ xác nhận hoặc Đang pha chế, không thể xóa lúc này."));

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                await using var tx = await _db.Database.BeginTransactionAsync();
                try
                {
                    var links = await _db.NguyenLieuToppings.Where(x => x.MaTopping == maTopping).ToListAsync();
                    if (links.Count > 0)
                        _db.NguyenLieuToppings.RemoveRange(links);

                    var catLinks = await _db.DanhMucToppings.Where(x => x.MaTopping == maTopping).ToListAsync();
                    if (catLinks.Count > 0)
                        _db.DanhMucToppings.RemoveRange(catLinks);

                    var toppingToDelete = await _db.Toppings.FindAsync(maTopping);
                    if (toppingToDelete != null)
                        _db.Toppings.Remove(toppingToDelete);

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            await BroadcastRefreshMenuAsync();
            return Ok(ApiResponse<bool>.Ok(true, "Đã xóa topping."));
        }

        // ==================== CÔNG THỨC ĐỊNH LƯỢNG MÓN (CONGTHUCDINHLUONG) ====================

        [HttpGet("recipe/{maMon}")]
        public async Task<IActionResult> GetRecipe(int maMon)
        {
            if (!await _db.MonAns.AnyAsync(m => m.MaMon == maMon))
                return NotFound(ApiResponse<List<RecipeItemDto>>.Fail("Không tìm thấy món."));

            var list = await _db.CongThucDinhLuongs
                .Include(r => r.NguyenLieu)
                .Where(r => r.MaMon == maMon)
                .OrderBy(r => r.MaNL)
                .Select(r => new RecipeItemDto
                {
                    MaNL = r.MaNL,
                    TenNL = r.NguyenLieu != null ? r.NguyenLieu.TenNL : string.Empty,
                    DonViTinh = r.NguyenLieu != null ? r.NguyenLieu.DonViTinh : string.Empty,
                    SoLuongCan = r.SoLuongCan
                })
                .ToListAsync();

            return Ok(ApiResponse<List<RecipeItemDto>>.Ok(list));
        }

        [HttpPost("recipe/{maMon}")]
        public async Task<IActionResult> SaveRecipe(int maMon, [FromBody] SaveRecipeRequest req)
        {
            if (!await _db.MonAns.AnyAsync(m => m.MaMon == maMon))
                return NotFound(ApiResponse<List<RecipeItemDto>>.Fail("Không tìm thấy món."));

            var items = req.Items ?? new List<RecipeItemInput>();
            var validationError = await ValidateRecipeItemsAsync(items);
            if (validationError != null)
                return BadRequest(ApiResponse<List<RecipeItemDto>>.Fail(validationError));

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                await using var tx = await _db.Database.BeginTransactionAsync();
                try
                {
                    var existing = await _db.CongThucDinhLuongs.Where(r => r.MaMon == maMon).ToListAsync();
                    if (existing.Count > 0)
                        _db.CongThucDinhLuongs.RemoveRange(existing);

                    foreach (var item in items)
                    {
                        _db.CongThucDinhLuongs.Add(new CongThucDinhLuong
                        {
                            MaMon = maMon,
                            MaNL = item.MaNL,
                            SoLuongCan = item.SoLuongCan
                        });
                    }

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            await BroadcastRefreshMenuAsync();
            return await GetRecipe(maMon);
        }

        // ==================== CÔNG THỨC ĐỊNH LƯỢNG TOPPING (NGUYENLIEU_TOPPING) ====================

        [HttpGet("topping-recipe/{maTopping}")]
        public async Task<IActionResult> GetToppingRecipe(int maTopping)
        {
            if (!await _db.Toppings.AnyAsync(t => t.MaTopping == maTopping))
                return NotFound(ApiResponse<List<RecipeItemDto>>.Fail("Không tìm thấy topping."));

            var list = await _db.NguyenLieuToppings
                .Include(r => r.NguyenLieu)
                .Where(r => r.MaTopping == maTopping)
                .OrderBy(r => r.MaNL)
                .Select(r => new RecipeItemDto
                {
                    MaNL = r.MaNL,
                    TenNL = r.NguyenLieu != null ? r.NguyenLieu.TenNL : string.Empty,
                    DonViTinh = r.NguyenLieu != null ? r.NguyenLieu.DonViTinh : string.Empty,
                    SoLuongCan = r.SoLuongCan
                })
                .ToListAsync();

            return Ok(ApiResponse<List<RecipeItemDto>>.Ok(list));
        }

        [HttpPost("topping-recipe/{maTopping}")]
        public async Task<IActionResult> SaveToppingRecipe(int maTopping, [FromBody] SaveRecipeRequest req)
        {
            if (!await _db.Toppings.AnyAsync(t => t.MaTopping == maTopping))
                return NotFound(ApiResponse<List<RecipeItemDto>>.Fail("Không tìm thấy topping."));

            var items = req.Items ?? new List<RecipeItemInput>();
            var validationError = await ValidateRecipeItemsAsync(items);
            if (validationError != null)
                return BadRequest(ApiResponse<List<RecipeItemDto>>.Fail(validationError));

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();
                await using var tx = await _db.Database.BeginTransactionAsync();
                try
                {
                    var existing = await _db.NguyenLieuToppings.Where(r => r.MaTopping == maTopping).ToListAsync();
                    if (existing.Count > 0)
                        _db.NguyenLieuToppings.RemoveRange(existing);

                    foreach (var item in items)
                    {
                        _db.NguyenLieuToppings.Add(new NguyenLieuTopping
                        {
                            MaTopping = maTopping,
                            MaNL = item.MaNL,
                            SoLuongCan = item.SoLuongCan
                        });
                    }

                    await _db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                catch
                {
                    await tx.RollbackAsync();
                    throw;
                }
            });

            await BroadcastRefreshMenuAsync();
            return await GetToppingRecipe(maTopping);
        }

        private async Task<string?> ValidateRecipeItemsAsync(List<RecipeItemInput> items)
        {
            if (items.Any(i => i.SoLuongCan <= 0))
                return "Số lượng định mức của từng nguyên liệu phải lớn hơn 0.";

            var distinctIds = items.Select(i => i.MaNL).Distinct().ToList();
            if (distinctIds.Count != items.Count)
                return "Mỗi nguyên liệu chỉ được xuất hiện một lần trong công thức.";

            if (distinctIds.Count > 0)
            {
                int foundCount = await _db.NguyenLieus.CountAsync(n => distinctIds.Contains(n.MaNL));
                if (foundCount != distinctIds.Count)
                    return "Có nguyên liệu không tồn tại trong hệ thống.";
            }

            return null;
        }
    }
}

