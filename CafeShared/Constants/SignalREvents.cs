using System;
using System.Collections.Generic;
using System.Text;

namespace CafeShared.Constants
{
    public static class SignalREvents
    {
        public const string HubUrl = "/cafehub";

        // Nhóm SignalR (Groups)
        public const string GroupQuanLy = "Group_QuanLy";
        public const string GroupKDS = "Group_KDS";
        public const string GroupKhachHang = "Group_KhachHang";
        public static string TableGroup(int maBan) => $"Table_{maBan}";

        // Server -> Client (Sự kiện lắng nghe trên WinForms)
        public const string ReceiveNewOrder = "ReceiveNewOrder";
        public const string PushToKDS = "PushToKDS";
        public const string UpdateOrderStatus = "UpdateOrderStatus";
        public const string NotifySupportRequest = "NotifySupportRequest";
        public const string UpdateTableStatus = "UpdateTableStatus";
        public const string NotifyPaymentSuccess = "NotifyPaymentSuccess";
        public const string LowStockWarning = "LowStockWarning";
        public const string RefreshMenu = "RefreshMenu";
        public const string NotifyItemOutOfStock = "NotifyItemOutOfStock";
        public const string SupportRequestResolved = "SupportRequestResolved";
        public const string NotifyTableSessionEnded = "NotifyTableSessionEnded";
        public const string NotifyTableTransferred = "NotifyTableTransferred";
        public const string StaffStatusChanged = "StaffStatusChanged";
    }

    public static class ShiftSchedules
    {
        public sealed record ShiftDefinition(string Name, string DisplayLabel, TimeSpan StartTime, TimeSpan EndTime);

        public static readonly ShiftDefinition[] All =
        {
            new("Ca Sáng", "Ca Sáng (07:00 - 12:00)", new TimeSpan(7, 0, 0), new TimeSpan(12, 0, 0)),
            new("Ca Chiều", "Ca Chiều (12:00 - 17:00)", new TimeSpan(12, 0, 0), new TimeSpan(17, 0, 0)),
            new("Ca Tối", "Ca Tối (17:00 - 22:00)", new TimeSpan(17, 0, 0), new TimeSpan(22, 0, 0)),
            new("Full-time", "Full-time (07:00 - 22:00)", new TimeSpan(7, 0, 0), new TimeSpan(22, 0, 0))
        };

        public static ShiftDefinition Resolve(string? shiftName, DateTime? referenceLocalTime = null)
        {
            if (!string.IsNullOrWhiteSpace(shiftName))
            {
                string norm = shiftName.Trim().ToLowerInvariant();
                if (norm.Contains("sáng") || norm.Contains("sang"))
                    return All[0];
                if (norm.Contains("chiều") || norm.Contains("chieu"))
                    return All[1];
                if (norm.Contains("tối") || norm.Contains("toi"))
                    return All[2];
                if (norm.Contains("full"))
                    return All[3];
            }

            TimeSpan now = (referenceLocalTime ?? DateTime.Now).TimeOfDay;
            if (now < new TimeSpan(12, 0, 0)) return All[0];
            if (now < new TimeSpan(17, 0, 0)) return All[1];
            return All[2];
        }
    }
    public static class TableStatus
    {
        public const string Trong = "Trong";
        public const string DangPhucVu = "DangPhucVu";
        public const string ChoThanhToan = "ChoThanhToan";
        public const string DatTruoc = "DatTruoc";
    }
    public static class OrderStatus
    {
        public const string ChoXacNhan = "ChoXacNhan";
        public const string DangPhaChe = "DangPhaChe";
        public const string DaHoanThanh = "DaHoanThanh";
        public const string DaThanhToan = "DaThanhToan";
        public const string DaHuy = "DaHuy";
    }
}
