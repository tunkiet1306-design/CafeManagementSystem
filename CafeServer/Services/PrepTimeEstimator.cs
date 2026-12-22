using CafeServer.Models;
using CafeShared.Constants;

namespace CafeServer.Services
{
    public static class PrepTimeEstimator
    {
        public static int EstimateBaseMinutes(IEnumerable<ChiTietHoaDon> lines)
        {
            double totalMinutes = 0;
            bool firstItem = true;

            foreach (var line in lines)
            {
                if (line.SoLuong <= 0) continue;

                string catName = line.MonAn?.DanhMuc?.TenDM ?? string.Empty;
                string itemName = line.MonAn?.TenMon ?? string.Empty;

                double basePerFirst;
                double extraPerCup;

                if (catName.Contains("Bánh", StringComparison.OrdinalIgnoreCase) || itemName.Contains("Bánh", StringComparison.OrdinalIgnoreCase))
                {
                    basePerFirst = 2.0;
                    extraPerCup = 0.8;
                }
                else if (catName.Contains("Đá xay", StringComparison.OrdinalIgnoreCase) || catName.Contains("Freeze", StringComparison.OrdinalIgnoreCase) || itemName.Contains("Freeze", StringComparison.OrdinalIgnoreCase))
                {
                    basePerFirst = 5.0;
                    extraPerCup = 2.0;
                }
                else if (catName.Contains("Trà", StringComparison.OrdinalIgnoreCase) || itemName.Contains("Trà", StringComparison.OrdinalIgnoreCase))
                {
                    basePerFirst = 3.5;
                    extraPerCup = 1.5;
                }
                else
                {
                    // Cà phê và đồ uống tiêu chuẩn
                    basePerFirst = 3.0;
                    extraPerCup = 1.5;
                }

                double toppingExtra = (!string.IsNullOrWhiteSpace(line.GhiChu) && line.GhiChu.Contains("Topping:", StringComparison.OrdinalIgnoreCase))
                    ? 0.5 * line.SoLuong
                    : 0.0;

                if (firstItem)
                {
                    totalMinutes += basePerFirst + Math.Max(0, line.SoLuong - 1) * extraPerCup + toppingExtra;
                    firstItem = false;
                }
                else
                {
                    totalMinutes += line.SoLuong * extraPerCup + toppingExtra;
                }
            }

            if (totalMinutes <= 0) return 3;
            return Math.Clamp((int)Math.Ceiling(totalMinutes), 2, 45);
        }

        public static int EstimateWithQueue(IEnumerable<ChiTietHoaDon> lines, int earlierBrewingOrdersCount)
        {
            int baseMins = EstimateBaseMinutes(lines);
            int queueAdd = Math.Min(20, Math.Max(0, earlierBrewingOrdersCount) * 2);
            return Math.Clamp(baseMins + queueAdd, 2, 60);
        }

        public static (int Minutes, DateTime? ReadyAt) ResolveForOrder(HoaDon order, int earlierBrewingOrdersCount = 0)
        {
            int mins = order.ThoiGianDuKienPhut.HasValue && order.ThoiGianDuKienPhut.Value > 0
                ? order.ThoiGianDuKienPhut.Value
                : EstimateWithQueue(order.ChiTietHoaDons, earlierBrewingOrdersCount);

            bool isActivePrep = order.TrangThaiDon == OrderStatus.ChoXacNhan
                                || order.TrangThaiDon == OrderStatus.DangPhaChe
                                || (order.TrangThaiDon == OrderStatus.DaThanhToan && !order.DaPhaCheXong);

            DateTime? readyAt = isActivePrep ? order.NgayLap.AddMinutes(mins) : null;
            return (mins, readyAt);
        }
    }
}
