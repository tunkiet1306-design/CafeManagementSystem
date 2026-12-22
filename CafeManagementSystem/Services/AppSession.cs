using CafeShared.DTOs;

namespace CafeManagementSystem.Services
{
    public static class AppSession
    {
        public static string ServerUrl { get; set; } = ClientConfigService.LoadServerUrl();
        public static string DeviceMode { get; set; } = DeviceModes.ClientKhachHang;
        public static LoginResponse? CurrentUser { get; set; }
        public static string? AccessToken { get; set; }
        public static int? CurrentTableId { get; set; }
        public static string? CurrentTableName { get; set; }
        public static bool IsTakeawayMode { get; set; }

        public static string ApplyServerUrl(string? rawUrl, bool persist = false)
        {
            string normalized = ClientConfigService.NormalizeUrl(rawUrl);
            ServerUrl = normalized;
            if (persist)
                ClientConfigService.SaveServerUrl(normalized);
            return normalized;
        }

        public static void Clear()
        {
            CurrentUser = null;
            AccessToken = null;
            CurrentTableId = null;
            CurrentTableName = null;
            IsTakeawayMode = false;
            NotificationService.ClearLocal();
        }
    }
}
