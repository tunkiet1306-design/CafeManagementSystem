using System.Diagnostics;

namespace CafeManagementSystem.Services
{
    internal static class PaymentHelper
    {
        public static bool TryOpenPaymentUrl(string? url, out string? errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(url)
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                errorMessage = "Liên kết cổng thanh toán không hợp lệ.";
                return false;
            }

            try
            {
                Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Không thể mở trình duyệt thanh toán: {ex.Message}";
                return false;
            }
        }

        public static async Task CancelPendingSessionSafeAsync(string? txnRef)
        {
            if (string.IsNullOrWhiteSpace(txnRef)) return;
            try
            {
                await ApiService.PostAsync<object, string>($"api/payment/cancel-session/{Uri.EscapeDataString(txnRef)}", new { });
            }
            catch { }
        }
    }
}
