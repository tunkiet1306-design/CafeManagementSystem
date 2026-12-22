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
        public static string CustomerGroup(int maKH) => $"Customer_{maKH}";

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
        public const string ForceLogout = "ForceLogout";
    }

    public static class ShiftSchedules
    {
        public sealed record ShiftDefinition(string Name, string DisplayLabel, TimeSpan StartTime, TimeSpan EndTime);

        public static readonly ShiftDefinition[] All =
        {
            new("Ca Sáng", "Ca Sáng (06:00 - 10:00)", new TimeSpan(6, 0, 0), new TimeSpan(10, 0, 0)),
            new("Ca Trưa", "Ca Trưa (10:00 - 14:00)", new TimeSpan(10, 0, 0), new TimeSpan(14, 0, 0)),
            new("Ca Chiều", "Ca Chiều (14:00 - 18:00)", new TimeSpan(14, 0, 0), new TimeSpan(18, 0, 0)),
            new("Ca Tối", "Ca Tối (18:00 - 22:00)", new TimeSpan(18, 0, 0), new TimeSpan(22, 0, 0)),
            new("Full-time 1", "Full-time 1 (06:00 - 14:00)", new TimeSpan(6, 0, 0), new TimeSpan(14, 0, 0)),
            new("Full-time 2", "Full-time 2 (14:00 - 22:00)", new TimeSpan(14, 0, 0), new TimeSpan(22, 0, 0))
        };

        public static bool TryResolveKnownShift(string? shiftName, out ShiftDefinition def)
        {
            if (!string.IsNullOrWhiteSpace(shiftName))
            {
                string norm = shiftName.Trim().ToLowerInvariant();
                if (norm.Contains("ft2") || norm.Contains("full-time 2") || norm.Contains("fulltime 2") || norm.Contains("full 2"))
                {
                    def = All[5];
                    return true;
                }
                if (norm.Contains("ft1") || norm.Contains("full-time 1") || norm.Contains("fulltime 1") || norm.Contains("full 1") || norm.Contains("full"))
                {
                    def = All[4];
                    return true;
                }
                if (norm.Contains("sáng") || norm.Contains("sang"))
                {
                    def = All[0];
                    return true;
                }
                if (norm.Contains("trưa") || norm.Contains("trua"))
                {
                    def = All[1];
                    return true;
                }
                if (norm.Contains("chiều") || norm.Contains("chieu"))
                {
                    def = All[2];
                    return true;
                }
                if (norm.Contains("tối") || norm.Contains("toi"))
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
            => TryResolveKnownShift(shiftName, out var def) && (def.EndTime - def.StartTime).TotalHours >= 8.0;

        public static bool HasTimeOverlap(ShiftDefinition a, ShiftDefinition b)
            => a.StartTime < b.EndTime && b.StartTime < a.EndTime;

        public static int GetStandardHours(ShiftDefinition def)
            => Math.Max(1, (int)Math.Round((def.EndTime - def.StartTime).TotalHours));

        /// <summary>
        /// Tính số phút làm việc thực tế nằm trong khung giờ chuẩn của ca và quy đổi thành tiền lương (làm tròn đến 1.000 đ).
        /// </summary>
        public static (int WorkedMinutes, decimal Salary) CalculateWorkedPayroll(
            ShiftDefinition def,
            DateTime ngayLam,
            DateTime checkIn,
            DateTime checkOut,
            decimal hourlyRate)
        {
            DateTime shiftStart = ngayLam.Date.Add(def.StartTime);
            DateTime shiftEnd = ngayLam.Date.Add(def.EndTime);
            DateTime effectiveStart = checkIn > shiftStart ? checkIn : shiftStart;
            DateTime effectiveEnd = checkOut < shiftEnd ? checkOut : shiftEnd;

            int workedMinutes = effectiveEnd > effectiveStart
                ? (int)Math.Round((effectiveEnd - effectiveStart).TotalMinutes)
                : 0;

            decimal salary = workedMinutes > 0 && hourlyRate > 0
                ? Math.Round(((workedMinutes / 60m) * hourlyRate) / 1000m, 0, MidpointRounding.AwayFromZero) * 1000m
                : 0m;

            return (workedMinutes, salary);
        }

        public static string FormatDuration(int totalMinutes)
        {
            if (totalMinutes <= 0) return "0p";
            int h = totalMinutes / 60;
            int m = totalMinutes % 60;
            return h > 0 ? $"{h}g {m:00}p" : $"{m}p";
        }

        public static ShiftDefinition Resolve(string? shiftName, DateTime? referenceLocalTime = null)
        {
            if (TryResolveKnownShift(shiftName, out var known))
                return known;

            TimeSpan now = (referenceLocalTime ?? DateTime.Now).TimeOfDay;
            if (now < new TimeSpan(10, 0, 0)) return All[0];
            if (now < new TimeSpan(14, 0, 0)) return All[1];
            if (now < new TimeSpan(18, 0, 0)) return All[2];
            return All[3];
        }

        /// <summary>
        /// Chọn ca làm việc phù hợp nhất cho thời điểm check-in hiện tại:
        /// ưu tiên ca mặc định của nhân viên nếu đang nằm trong khung giờ được phép check-in,
        /// ngược lại tự động chọn ca đang mở theo giờ hiện tại.
        /// </summary>
        public static ShiftDefinition ResolveBestActiveShift(string? preferredShiftName, DateTime nowLocal)
        {
            if (TryResolveKnownShift(preferredShiftName, out var preferred) &&
                TryValidateCheckInWindow(preferred, nowLocal, out _))
            {
                return preferred;
            }

            // Ưu tiên các ca 4 tiếng chuẩn đang ở trong khung giờ làm việc thực tế
            foreach (var def in All.Take(4))
            {
                if (nowLocal.TimeOfDay >= def.StartTime && nowLocal.TimeOfDay <= def.EndTime)
                    return def;
            }

            // Kế tiếp ưu tiên ca đang nằm trong cửa sổ cho phép check-in sớm 90 phút
            foreach (var def in All.Take(4))
            {
                if (TryValidateCheckInWindow(def, nowLocal, out _))
                    return def;
            }

            return Resolve(preferredShiftName, nowLocal);
        }
    }
    public static class OrderTypes
    {
        public const string TaiQuan = "TaiQuan";
        public const string MangVe = "MangVe";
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
