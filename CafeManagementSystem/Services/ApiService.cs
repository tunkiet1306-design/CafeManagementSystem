using CafeShared.DTOs;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace CafeManagementSystem.Services
{
    public static class ApiService
    {
        // Timeout 75 giây để chịu được độ trễ cold-start trên Cloud PaaS (Render/Railway) và xác thực đa ảnh AI
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(75) };
        private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

        private static string BuildUrl(string endpoint)
            => $"{AppSession.ServerUrl.TrimEnd('/')}/{endpoint.TrimStart('/')}";

        private static HttpRequestMessage CreateRequest(HttpMethod method, string endpoint, object? payload = null)
        {
            var req = new HttpRequestMessage(method, BuildUrl(endpoint));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            if (!string.IsNullOrWhiteSpace(AppSession.AccessToken))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AppSession.AccessToken);
            }

            if (payload != null)
            {
                req.Content = JsonContent.Create(payload);
            }

            return req;
        }

        private static async Task<ApiResponse<T>> ParseResponseAsync<T>(HttpResponseMessage resp)
        {
            string raw = await resp.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(raw))
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized)
                    return ApiResponse<T>.Fail("Phiên đăng nhập đã hết hạn hoặc chưa xác thực. Vui lòng đăng nhập lại.");
                if (resp.StatusCode == HttpStatusCode.Forbidden)
                    return ApiResponse<T>.Fail("Tài khoản của bạn không có quyền thực hiện thao tác này.");

                return ApiResponse<T>.Fail($"Server không phản hồi dữ liệu (HTTP {(int)resp.StatusCode}).");
            }

            try
            {
                var result = JsonSerializer.Deserialize<ApiResponse<T>>(raw, _jsonOpts);
                return result ?? ApiResponse<T>.Fail($"Lỗi đọc phản hồi (HTTP {(int)resp.StatusCode}).");
            }
            catch
            {
                string preview = raw.Length > 200 ? raw[..200] + "..." : raw;
                return ApiResponse<T>.Fail($"Lỗi từ Server (HTTP {(int)resp.StatusCode}): {preview}");
            }
        }

        private static ApiResponse<T> HandleNetworkException<T>(Exception ex)
        {
            if (ex is TaskCanceledException)
            {
                return ApiResponse<T>.Fail(
                    $"Hết thời gian chờ phản hồi từ Server ({AppSession.ServerUrl}). " +
                    "Nếu dùng Cloud miễn phí (Render), Server có thể đang khởi động lại — vui lòng thử lại sau vài giây.");
            }

            return ApiResponse<T>.Fail($"Không thể kết nối tới Server ({AppSession.ServerUrl}): {ex.Message}");
        }

        public static async Task<ApiResponse<T>> GetAsync<T>(string endpoint)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Get, endpoint);
                using var resp = await _http.SendAsync(req);
                return await ParseResponseAsync<T>(resp);
            }
            catch (Exception ex)
            {
                return HandleNetworkException<T>(ex);
            }
        }

        public static async Task<ApiResponse<TRes>> PostAsync<TReq, TRes>(string endpoint, TReq payload)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Post, endpoint, payload);
                using var resp = await _http.SendAsync(req);
                return await ParseResponseAsync<TRes>(resp);
            }
            catch (Exception ex)
            {
                return HandleNetworkException<TRes>(ex);
            }
        }

        public static async Task<ApiResponse<TRes>> PutAsync<TReq, TRes>(string endpoint, TReq payload)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Put, endpoint, payload);
                using var resp = await _http.SendAsync(req);
                return await ParseResponseAsync<TRes>(resp);
            }
            catch (Exception ex)
            {
                return HandleNetworkException<TRes>(ex);
            }
        }

        public static async Task<ApiResponse<TRes>> DeleteAsync<TRes>(string endpoint)
        {
            try
            {
                using var req = CreateRequest(HttpMethod.Delete, endpoint);
                using var resp = await _http.SendAsync(req);
                return await ParseResponseAsync<TRes>(resp);
            }
            catch (Exception ex)
            {
                return HandleNetworkException<TRes>(ex);
            }
        }
    }
}
