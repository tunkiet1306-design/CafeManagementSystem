using CafeServer.Data;
using CafeServer.Models;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Services
{
    /// <summary>
    /// Helper dùng chung để làm sạch ghi chú tự do và tính/hoàn định lượng nguyên liệu (Món + Topping),
    /// tránh lặp logic giữa OrdersController, KdsController và TablesController.
    /// </summary>
    public static class OrderIngredientHelper
    {
        public const decimal SizeLIngredientMultiplier = 1.3m;

        private static readonly HashSet<string> DiscreteUnits = new(StringComparer.OrdinalIgnoreCase)
        {
            "cái", "phần", "lon", "chai", "hộp", "gói", "miếng", "ly", "chiếc"
        };

        public static bool IsScalableIngredientUnit(string? donViTinh)
            => string.IsNullOrWhiteSpace(donViTinh) || !DiscreteUnits.Contains(donViTinh.Trim());

        public static decimal GetSizeMultiplier(string? size)
            => !string.IsNullOrWhiteSpace(size) && size.Trim().Equals("L", StringComparison.OrdinalIgnoreCase)
                ? SizeLIngredientMultiplier
                : 1.0m;

        public static decimal GetSizeMultiplierFromNote(string? ghiChu)
        {
            if (string.IsNullOrWhiteSpace(ghiChu)) return 1.0m;

            foreach (var part in ghiChu.Split('|', StringSplitOptions.TrimEntries))
            {
                if (part.StartsWith("Ghi chú:", StringComparison.OrdinalIgnoreCase))
                    break;
                if (part.Equals("Size L", StringComparison.OrdinalIgnoreCase))
                    return SizeLIngredientMultiplier;
            }

            return 1.0m;
        }

        public static decimal ScaleRecipeQuantity(decimal baseQty, decimal sizeMultiplier, string? donViTinh)
        {
            if (sizeMultiplier == 1.0m || !IsScalableIngredientUnit(donViTinh))
                return baseQty;

            return Math.Round(baseQty * sizeMultiplier, 2, MidpointRounding.AwayFromZero);
        }

        public static string SanitizeFreeTextNote(string? note)
        {
            if (string.IsNullOrWhiteSpace(note)) return string.Empty;
            // Không cho phép ký tự phân tách '|' trong ghi chú tự do làm giả đoạn "Topping: ..."
            return note.Replace('|', '/').Trim();
        }

        public sealed class IngredientUsageCatalog
        {
            public Dictionary<int, (string DonViTinh, decimal DonGiaNhap)> Ingredients { get; init; } = new();
            public ILookup<int, (int MaNL, decimal SoLuongCan)> RecipeByMon { get; init; } = null!;
            public Dictionary<string, int> ToppingIdByName { get; init; } = new(StringComparer.OrdinalIgnoreCase);
            public ILookup<int, (int MaNL, decimal SoLuongCan)> ToppingRecipeByTop { get; init; } = null!;

            public Dictionary<int, decimal> ComputeLineUsage(int maMon, int soLuong, string? ghiChu)
            {
                var usage = new Dictionary<int, decimal>();
                if (soLuong <= 0) return usage;

                decimal sizeMult = GetSizeMultiplierFromNote(ghiChu);
                foreach (var (maNL, baseQty) in RecipeByMon[maMon])
                {
                    string? unit = Ingredients.TryGetValue(maNL, out var meta) ? meta.DonViTinh : null;
                    decimal perUnit = ScaleRecipeQuantity(baseQty, sizeMult, unit);
                    usage[maNL] = usage.GetValueOrDefault(maNL) + (perUnit * soLuong);
                }

                foreach (var toppingName in ExtractStructuredToppingNames(ghiChu))
                {
                    if (!ToppingIdByName.TryGetValue(toppingName, out int maTopping))
                        continue;

                    foreach (var (maNL, qty) in ToppingRecipeByTop[maTopping])
                        usage[maNL] = usage.GetValueOrDefault(maNL) + (qty * soLuong);
                }

                return usage;
            }

            public decimal ComputeLineCost(int maMon, int soLuong, string? ghiChu)
            {
                var usage = ComputeLineUsage(maMon, soLuong, ghiChu);
                decimal cost = 0m;
                foreach (var kv in usage)
                {
                    if (Ingredients.TryGetValue(kv.Key, out var meta) && meta.DonGiaNhap > 0m)
                        cost += kv.Value * meta.DonGiaNhap;
                }
                return cost;
            }
        }

        public static async Task<IngredientUsageCatalog> LoadUsageCatalogAsync(CafeDbContext db, CancellationToken ct = default)
        {
            var ingredients = await db.NguyenLieus
                .AsNoTracking()
                .Select(n => new { n.MaNL, n.DonViTinh, n.DonGiaNhap })
                .ToListAsync(ct);

            var recipes = await db.CongThucDinhLuongs
                .AsNoTracking()
                .Select(r => new { r.MaMon, r.MaNL, r.SoLuongCan })
                .ToListAsync(ct);

            var toppings = await db.Toppings
                .AsNoTracking()
                .Select(t => new { t.MaTopping, t.TenTopping })
                .ToListAsync(ct);

            var topRecipes = await db.NguyenLieuToppings
                .AsNoTracking()
                .Select(tr => new { tr.MaTopping, tr.MaNL, tr.SoLuongCan })
                .ToListAsync(ct);

            var topDict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in toppings)
            {
                if (!string.IsNullOrWhiteSpace(t.TenTopping))
                    topDict.TryAdd(t.TenTopping.Trim(), t.MaTopping);
            }

            return new IngredientUsageCatalog
            {
                Ingredients = ingredients.ToDictionary(x => x.MaNL, x => (x.DonViTinh, x.DonGiaNhap)),
                RecipeByMon = recipes.ToLookup(x => x.MaMon, x => (x.MaNL, x.SoLuongCan)),
                ToppingIdByName = topDict,
                ToppingRecipeByTop = topRecipes.ToLookup(x => x.MaTopping, x => (x.MaNL, x.SoLuongCan))
            };
        }

        public static async Task<Dictionary<int, decimal>> ComputeRequiredIngredientsAsync(
            CafeDbContext db,
            IEnumerable<ChiTietHoaDon> lines)
        {
            var lineList = lines.ToList();
            var needed = new Dictionary<int, decimal>();
            if (lineList.Count == 0) return needed;

            var monIds = lineList.Select(c => c.MaMon).Distinct().ToList();
            var recipes = await db.CongThucDinhLuongs
                .Include(r => r.NguyenLieu)
                .Where(r => monIds.Contains(r.MaMon))
                .ToListAsync();

            var allToppings = await db.Toppings.ToListAsync();
            var toppingRecipes = await db.NguyenLieuToppings.ToListAsync();

            foreach (var line in lineList)
            {
                decimal sizeMult = GetSizeMultiplierFromNote(line.GhiChu);
                foreach (var r in recipes.Where(x => x.MaMon == line.MaMon))
                {
                    decimal perUnit = ScaleRecipeQuantity(r.SoLuongCan, sizeMult, r.NguyenLieu?.DonViTinh);
                    needed[r.MaNL] = needed.GetValueOrDefault(r.MaNL) + (perUnit * line.SoLuong);
                }

                foreach (var toppingName in ExtractStructuredToppingNames(line.GhiChu))
                {
                    var tp = allToppings.FirstOrDefault(t => t.TenTopping.Equals(toppingName, StringComparison.OrdinalIgnoreCase));
                    if (tp == null) continue;

                    foreach (var tr in toppingRecipes.Where(x => x.MaTopping == tp.MaTopping))
                        needed[tr.MaNL] = needed.GetValueOrDefault(tr.MaNL) + (tr.SoLuongCan * line.SoLuong);
                }
            }

            return needed;
        }

        public static async Task RefundIngredientsAsync(
            CafeDbContext db,
            IEnumerable<ChiTietHoaDon> lines)
        {
            var needed = await ComputeRequiredIngredientsAsync(db, lines);
            foreach (int maNL in needed.Keys.OrderBy(id => id))
            {
                var nl = await db.NguyenLieus
                    .FromSqlInterpolated($"SELECT * FROM NGUYENLIEU WITH (UPDLOCK, ROWLOCK) WHERE MaNL = {maNL}")
                    .FirstOrDefaultAsync();
                if (nl != null)
                    nl.SoLuongTon += needed[maNL];
            }
        }

        public static IEnumerable<string> ExtractStructuredToppingNames(string? ghiChu)
        {
            if (string.IsNullOrWhiteSpace(ghiChu)) yield break;

            var parts = ghiChu.Split('|', StringSplitOptions.TrimEntries);
            foreach (var part in parts)
            {
                // Phần ghi chú tự do luôn nằm sau cùng bắt đầu bằng "Ghi chú:" -> dừng parse topping
                if (part.StartsWith("Ghi chú:", StringComparison.OrdinalIgnoreCase))
                    yield break;

                if (!part.StartsWith("Topping:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var names = part["Topping:".Length..]
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                foreach (var name in names)
                    yield return name;

                yield break;
            }
        }

        public static async Task<OrderDto?> BuildOrderDtoAsync(CafeDbContext db, int maHD)
        {
            var hd = await db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn).ThenInclude(m => m!.DanhMuc)
                .FirstOrDefaultAsync(h => h.MaHD == maHD);

            return hd == null ? null : MapOrderDto(hd);
        }

        public static OrderDto MapOrderDto(HoaDon h)
        {
            var (etaMinutes, readyAt) = PrepTimeEstimator.ResolveForOrder(h);
            string loaiDon = string.IsNullOrWhiteSpace(h.LoaiDon)
                ? (h.MaBan.HasValue ? OrderTypes.TaiQuan : OrderTypes.MangVe)
                : h.LoaiDon;
            string tenBan = loaiDon == OrderTypes.MangVe || !h.MaBan.HasValue
                ? "Mang về"
                : (h.Ban?.TenBan ?? $"Bàn {h.MaBan}");

            return new OrderDto
            {
                MaHD = h.MaHD,
                NgayLap = h.NgayLap,
                MaBan = h.MaBan,
                TenBan = tenBan,
                LoaiDon = loaiDon,
                MaKH = h.MaKH,
                TenKH = h.KhachHang?.TenKH ?? "Khách lẻ",
                TongTien = h.TongTien,
                TienGiam = h.TienGiam,
                TrangThaiDon = h.TrangThaiDon,
                PhuongThucTT = h.PhuongThucTT,
                ThoiGianDuKienPhut = etaMinutes,
                ThoiGianDuKienXong = readyAt,
                DaPhaCheXong = h.DaPhaCheXong,
                Items = h.ChiTietHoaDons.Select(c => new OrderItemDto
                {
                    MaCTHD = c.MaCTHD,
                    MaMon = c.MaMon,
                    TenMon = c.MonAn?.TenMon ?? $"Món #{c.MaMon}",
                    SoLuong = c.SoLuong,
                    DonGia = c.DonGia,
                    GiaTopping = c.GiaTopping,
                    GhiChu = c.GhiChu
                }).ToList()
            };
        }
    }
}
