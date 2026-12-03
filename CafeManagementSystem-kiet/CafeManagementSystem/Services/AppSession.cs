using CafeShared.DTOs;
namespace CafeManagementSystem.Services
{
    public static class AppSession
    {
        public static string ServerUrl { get; set; } = "http://localhost:5000";
        public static string DeviceMode { get; set; } = DeviceModes.ClientKhachHang;
        public static LoginResponse? CurrentUser { get; set; }
        public static int? CurrentTableId { get; set; }
        public static string? CurrentTableName { get; set; }

        public static void Clear()
        {
            CurrentUser = null;
            CurrentTableId = null;
            CurrentTableName = null;
        }
    }
}
