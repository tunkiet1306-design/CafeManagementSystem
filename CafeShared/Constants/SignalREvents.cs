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
            new("Full-time", "Full-time (08:00 - 17:00)", new TimeSpan(8, 0, 0), new TimeSpan(17, 0, 0))
        };

        public static bool TryResolveKnownShift(string? shiftName, out ShiftDefinition def)
        {
            if (!string.IsNullOrWhiteSpace(shiftName))
            {
                string norm = shiftName.Trim().ToLowerInvariant();
                if (norm.Contains("sáng") || norm.Contains("sang"))
                {
                    def = All[0];
                    return true;
                }
                if (norm.Contains("chiều") || norm.Contains("chieu"))
                {
                    def = All[1];
                    return true;
                }
                if (norm.Contains("tối") || norm.Contains("toi"))
                {
                    def = All[2];
                    return true;
                }
                if (norm.Contains("full"))
                {
                    def = All[3];
                    return true;
                }
            }

            def = All[0];
            return false;
        }

        public static bool TryValidateCheckInWindow(ShiftDefinition def, DateTime nowLocal, out string? errorMessage)
        {
            DateTime today = nowLocal.Date;
            DateTime windowStart = today.Add(def.StartTime).AddMinutes(-90);
            DateTime windowEnd = today.Add(def.EndTime);

            if (nowLocal < windowStart)
            {
                errorMessage = $"Chưa đến giờ vào {def.DisplayLabel}. Chỉ được check-in từ {windowStart:HH:mm} (trước giờ ca tối đa 90 phút).";
                return false;
            }

            if (nowLocal > windowEnd)
            {
                errorMessage = $"Đã quá giờ kết thúc {def.DisplayLabel} ({windowEnd:HH:mm}). Vui lòng chọn ca phù hợp hoặc liên hệ Quản lý.";
                return false;
            }

            errorMessage = null;
            return true;
        }

        public static bool IsFullTime(string? shiftName)
            => TryResolveKnownShift(shiftName, out var def) && def.Name.Equals("Full-time", StringComparison.OrdinalIgnoreCase);

        public static ShiftDefinition Resolve(string? shiftName, DateTime? referenceLocalTime = null)
        {
            if (TryResolveKnownShift(shiftName, out var known))
                return known;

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
