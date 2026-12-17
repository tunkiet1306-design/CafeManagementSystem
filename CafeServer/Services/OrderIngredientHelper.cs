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
        public static string SanitizeFreeTextNote(string? note)
        {
            if (string.IsNullOrWhiteSpace(note)) return string.Empty;
            // Không cho phép ký tự phân tách '|' trong ghi chú tự do làm giả đoạn "Topping: ..."
            return note.Replace('|', '/').Trim();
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
                .Where(r => monIds.Contains(r.MaMon))
                .ToListAsync();

            var allToppings = await db.Toppings.ToListAsync();
            var toppingRecipes = await db.NguyenLieuToppings.ToListAsync();

            foreach (var line in lineList)
            {
                foreach (var r in recipes.Where(x => x.MaMon == line.MaMon))
                    needed[r.MaNL] = needed.GetValueOrDefault(r.MaNL) + (r.SoLuongCan * line.SoLuong);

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
