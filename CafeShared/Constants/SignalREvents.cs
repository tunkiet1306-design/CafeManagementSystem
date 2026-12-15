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
