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
        private const int ForecastWindowDays = 7;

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

        private async Task<Dictionary<int, decimal>> Compute7DayConsumptionByIngredientAsync(CancellationToken ct)
        {
            DateTime since = DateTime.Today.AddDays(-(ForecastWindowDays - 1));
            var consumed = new Dictionary<int, decimal>();

            // 1. Tiêu thụ từ đơn hàng đã duyệt / đang pha / hoàn thành / đã thanh toán trong 7 ngày gần nhất (có Size L 1.3x + Topping)
            var recentOrderLines = await (
                from c in _db.ChiTietHoaDons.AsNoTracking()
                join h in _db.HoaDons.AsNoTracking() on c.MaHD equals h.MaHD
                where h.NgayLap >= since
                   && h.TrangThaiDon != OrderStatus.DaHuy
                   && h.TrangThaiDon != OrderStatus.ChoXacNhan
                select new { c.MaMon, c.SoLuong, c.GhiChu })
                .ToListAsync(ct);

            if (recentOrderLines.Count > 0)
            {
                var catalog = await OrderIngredientHelper.LoadUsageCatalogAsync(_db, ct);
                foreach (var line in recentOrderLines)
                {
                    var lineUsage = catalog.ComputeLineUsage(line.MaMon, line.SoLuong, line.GhiChu);
                    foreach (var kv in lineUsage)
                        consumed[kv.Key] = consumed.GetValueOrDefault(kv.Key) + kv.Value;
                }
            }

            // 2. Cộng thêm phiếu xuất kho thủ công (hao hụt / xuất quầy) trong 7 ngày gần nhất
            var manualExports = await _db.PhieuKhos
                .AsNoTracking()
                .Where(p => p.NgayLap >= since && p.LoaiPhieu == "Xuat")
                .GroupBy(p => p.MaNL)
                .Select(g => new { MaNL = g.Key, Total = g.Sum(x => x.SoLuong) })
                .ToListAsync(ct);

            foreach (var exp in manualExports)
                consumed[exp.MaNL] = consumed.GetValueOrDefault(exp.MaNL) + exp.Total;

            return consumed;
        }

        private static decimal RoundRestockSuggestion(decimal rawQty, string? donViTinh)
        {
            if (rawQty <= 0m) return 0m;
            if (!OrderIngredientHelper.IsScalableIngredientUnit(donViTinh))
                return Math.Ceiling(rawQty);

            if (rawQty <= 100m)
                return Math.Ceiling(rawQty / 10m) * 10m;
            if (rawQty <= 1000m)
                return Math.Ceiling(rawQty / 50m) * 50m;
            return Math.Ceiling(rawQty / 100m) * 100m;
        }

        private static int UrgencyRank(string urgency) => urgency switch
        {
            "KhanCap" => 0,
            "CanhBao" => 1,
            "ChuY" => 2,
            _ => 3
        };

        private static IngredientDto ToIngredientDto(NguyenLieu n, decimal consumed7Days = 0m)
        {
            bool isLowStock = n.SoLuongTon <= n.MucToiThieu;
            decimal avgPerDay = Math.Round(consumed7Days / ForecastWindowDays, 2, MidpointRounding.AwayFromZero);
            double? daysLeft = avgPerDay > 0m
                ? Math.Round((double)(n.SoLuongTon / avgPerDay), 1)
                : null;

            string urgency;
            string forecastLabel;

            if (n.SoLuongTon <= 0m)
            {
                urgency = "KhanCap";
                forecastLabel = "Hết hàng (0 ngày)";
            }
            else if (daysLeft.HasValue && daysLeft.Value <= 2.0)
            {
                urgency = "KhanCap";
                forecastLabel = $"Khẩn cấp (~{daysLeft.Value:0.#} ngày)";
            }
            else if (isLowStock)
            {
                urgency = "KhanCap";
                forecastLabel = daysLeft.HasValue
                    ? $"Dưới ngưỡng (~{daysLeft.Value:0.#} ngày)"
                    : "Dưới mức tối thiểu";
            }
            else if ((daysLeft.HasValue && daysLeft.Value <= 5.0) || n.SoLuongTon <= n.MucToiThieu * 1.4m)
            {
                urgency = "CanhBao";
                forecastLabel = daysLeft.HasValue
                    ? $"Cảnh báo (~{daysLeft.Value:0.#} ngày)"
                    : "Gần ngưỡng tối thiểu";
            }
            else if (daysLeft.HasValue && daysLeft.Value <= 10.0)
            {
                urgency = "ChuY";
                forecastLabel = $"Chú ý (~{daysLeft.Value:0.#} ngày)";
            }
            else
            {
                urgency = "AnToan";
                forecastLabel = daysLeft.HasValue
                    ? $"An toàn (~{daysLeft.Value:0.#} ngày)"
                    : "Ổn định (chưa phát sinh)";
            }

            // Gợi ý nhập đủ dùng cho 7 ngày kế tiếp + tồn đệm bằng mức tối thiểu
            decimal targetStock = Math.Max(n.MucToiThieu * 2m, (avgPerDay * ForecastWindowDays) + n.MucToiThieu);
            decimal suggestedQty = (urgency is "KhanCap" or "CanhBao" || n.SoLuongTon < targetStock)
                ? RoundRestockSuggestion(targetStock - n.SoLuongTon, n.DonViTinh)
                : 0m;

            decimal stockValue = Math.Round(n.SoLuongTon * n.DonGiaNhap, 0, MidpointRounding.AwayFromZero);
            decimal restockCost = Math.Round(suggestedQty * n.DonGiaNhap, 0, MidpointRounding.AwayFromZero);

            return new IngredientDto
            {
                MaNL = n.MaNL,
                TenNL = n.TenNL,
                DonViTinh = n.DonViTinh,
                SoLuongTon = n.SoLuongTon,
                MucToiThieu = n.MucToiThieu,
                IsLowStock = isLowStock,
                NhaCungCap = n.NhaCungCap,
                DonGiaNhap = n.DonGiaNhap,
                GiaTriTonKho = stockValue,
                TieuThu7Ngay = Math.Round(consumed7Days, 2, MidpointRounding.AwayFromZero),
                TieuThuBinhQuanNgay = avgPerDay,
                SoNgayConLai = daysLeft,
                MucDoKhanCap = urgency,
                NhanDuBao = forecastLabel,
                GoiYNhapThem = suggestedQty,
                ChiPhiNhapDuKien = restockCost
            };
        }

        [HttpGet("ingredients")]
        public async Task<IActionResult> GetIngredients(
            [FromQuery] string? keyword,
            [FromQuery] bool onlyLowStock = false,
            CancellationToken ct = default)
        {
            var query = _db.NguyenLieus.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                string kw = keyword.Trim();
                query = query.Where(n => n.TenNL.Contains(kw) || (n.NhaCungCap != null && n.NhaCungCap.Contains(kw)));
            }

            var entities = await query.ToListAsync(ct);
            var consumed7dMap = await Compute7DayConsumptionByIngredientAsync(ct);

            var enriched = entities
                .Select(n => ToIngredientDto(n, consumed7dMap.GetValueOrDefault(n.MaNL)))
                .Where(dto => !onlyLowStock || dto.IsLowStock || dto.MucDoKhanCap is "KhanCap" or "CanhBao")
                .OrderBy(dto => UrgencyRank(dto.MucDoKhanCap))
                .ThenBy(dto => dto.SoNgayConLai ?? double.MaxValue)
                .ThenBy(dto => dto.TenNL)
                .ToList();

            return Ok(ApiResponse<List<IngredientDto>>.Ok(enriched));
        }

        [HttpPost("ingredients")]
        public async Task<IActionResult> CreateIngredient([FromBody] UpsertIngredientRequest req)
        {
            string name = req.TenNL?.Trim() ?? string.Empty;
            string unit = req.DonViTinh?.Trim() ?? string.Empty;
            string? supplier = string.IsNullOrWhiteSpace(req.NhaCungCap) ? null : req.NhaCungCap.Trim();

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit))
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu và đơn vị tính không được để trống."));
            if (name.Length > 100 || unit.Length > 20)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu tối đa 100 ký tự và đơn vị tính tối đa 20 ký tự."));
            if (supplier != null && supplier.Length > 120)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nhà cung cấp tối đa 120 ký tự."));

            if (req.SoLuongTon < 0 || req.MucToiThieu < 0 || req.DonGiaNhap < 0)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Số lượng tồn, mức tối thiểu và đơn giá nhập không được âm."));

            bool exists = await _db.NguyenLieus.AnyAsync(n => n.TenNL.ToLower() == name.ToLower());
            if (exists)
                return Conflict(ApiResponse<IngredientDto>.Fail($"Nguyên liệu '{name}' đã tồn tại."));

            var entity = new NguyenLieu
            {
                TenNL = name,
                DonViTinh = unit,
                SoLuongTon = req.SoLuongTon,
                MucToiThieu = req.MucToiThieu,
                NhaCungCap = supplier,
                DonGiaNhap = req.DonGiaNhap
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
            string? supplier = string.IsNullOrWhiteSpace(req.NhaCungCap) ? null : req.NhaCungCap.Trim();

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit))
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu và đơn vị tính không được để trống."));
            if (name.Length > 100 || unit.Length > 20)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nguyên liệu tối đa 100 ký tự và đơn vị tính tối đa 20 ký tự."));
            if (supplier != null && supplier.Length > 120)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Tên nhà cung cấp tối đa 120 ký tự."));

            if (req.SoLuongTon < 0 || req.MucToiThieu < 0 || req.DonGiaNhap < 0)
                return BadRequest(ApiResponse<IngredientDto>.Fail("Số lượng tồn, mức tối thiểu và đơn giá nhập không được âm."));

            bool duplicate = await _db.NguyenLieus.AnyAsync(n => n.MaNL != maNL && n.TenNL.ToLower() == name.ToLower());
            if (duplicate)
                return Conflict(ApiResponse<IngredientDto>.Fail($"Nguyên liệu '{name}' đã tồn tại."));

            entity.TenNL = name;
            entity.DonViTinh = unit;
            entity.SoLuongTon = req.SoLuongTon;
            entity.MucToiThieu = req.MucToiThieu;
            entity.NhaCungCap = supplier;
            entity.DonGiaNhap = req.DonGiaNhap;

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
            var query = from p in _db.PhieuKhos.AsNoTracking()
                        join nl in _db.NguyenLieus.AsNoTracking() on p.MaNL equals nl.MaNL
                        join nv in _db.NhanViens.AsNoTracking() on p.MaNV equals nv.MaNV
                        select new StockSlipDto
                        {
                            MaPhieu = p.MaPhieu,
                            NgayLap = p.NgayLap,
                            LoaiPhieu = p.LoaiPhieu,
                            SoLuong = p.SoLuong,
                            DonGiaNhap = p.DonGiaNhap > 0 ? p.DonGiaNhap : nl.DonGiaNhap,
                            ThanhTien = p.ThanhTien > 0 ? p.ThanhTien : Math.Round(p.SoLuong * (p.DonGiaNhap > 0 ? p.DonGiaNhap : nl.DonGiaNhap), 0),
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

        // UC17: Lập phiếu Nhập / Xuất kho trong Transaction; tính đơn giá nhập & thành tiền; bắn LowStockWarning khi <= MucToiThieu
        [HttpPost("slips")]
        public async Task<IActionResult> CreateStockSlip([FromBody] CreateStockSlipRequest req)
        {
            string loai = req.LoaiPhieu?.Trim() ?? string.Empty;
            if (loai != "Nhap" && loai != "Xuat")
                return BadRequest(ApiResponse<StockSlipDto>.Fail("Loại phiếu phải là 'Nhap' hoặc 'Xuat'."));

            if (req.SoLuong <= 0)
                return BadRequest(ApiResponse<StockSlipDto>.Fail("Số lượng nhập/xuất phải lớn hơn 0."));

            if (req.DonGiaNhap.HasValue && req.DonGiaNhap.Value < 0)
                return BadRequest(ApiResponse<StockSlipDto>.Fail("Đơn giá nhập không được âm."));

            int? callerId = CallerClaimsHelper.GetUserId(User);
            if (!callerId.HasValue)
                return Unauthorized(ApiResponse<StockSlipDto>.Fail("Phiên đăng nhập không hợp lệ."));

            var staff = await _db.NhanViens.FindAsync(callerId.Value);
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

                    decimal unitCost = req.DonGiaNhap.HasValue && req.DonGiaNhap.Value > 0m
                        ? req.DonGiaNhap.Value
                        : ingredient.DonGiaNhap;
                    decimal totalCost = Math.Round(req.SoLuong * unitCost, 0, MidpointRounding.AwayFromZero);

                    ingredient.SoLuongTon = loai == "Nhap"
                        ? ingredient.SoLuongTon + req.SoLuong
                        : ingredient.SoLuongTon - req.SoLuong;

                    // Khi nhập hàng có đơn giá mới > 0 -> cập nhật đơn giá nhập tham chiếu mới nhất cho nguyên liệu
                    if (loai == "Nhap" && req.DonGiaNhap.HasValue && req.DonGiaNhap.Value > 0m)
                        ingredient.DonGiaNhap = req.DonGiaNhap.Value;

                    slip = new PhieuKho
                    {
                        NgayLap = DateTime.Now,
                        LoaiPhieu = loai,
                        SoLuong = req.SoLuong,
                        DonGiaNhap = unitCost,
                        ThanhTien = totalCost,
                        GhiChu = string.IsNullOrWhiteSpace(req.GhiChu) ? null : req.GhiChu.Trim(),
                        MaNV = callerId.Value,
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
                DonGiaNhap = slip.DonGiaNhap,
                ThanhTien = slip.ThanhTien,
                GhiChu = slip.GhiChu,
                MaNV = slip.MaNV,
                TenNV = staff.HoTen,
                MaNL = ingredient.MaNL,
                TenNL = ingredient.TenNL,
                DonViTinh = ingredient.DonViTinh
            };

            string msg = loai == "Nhap"
                ? $"Đã lập phiếu nhập {req.SoLuong:0.##} {ingredient.DonViTinh} '{ingredient.TenNL}' (Thành tiền: {slip.ThanhTien:N0} đ)."
                : $"Đã lập phiếu xuất {req.SoLuong:0.##} {ingredient.DonViTinh} '{ingredient.TenNL}' (Giá trị: {slip.ThanhTien:N0} đ).";

            if (ingredient.SoLuongTon <= ingredient.MucToiThieu)
                msg += $" Cảnh báo: Tồn kho còn {ingredient.SoLuongTon:0.##} {ingredient.DonViTinh} (<= mức tối thiểu).";

            return Ok(ApiResponse<StockSlipDto>.Ok(dto, msg));
        }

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
