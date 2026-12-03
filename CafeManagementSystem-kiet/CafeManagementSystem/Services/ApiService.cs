using CafeShared.DTOs;
using System.Net.Http.Json;
using System.Text.Json;

namespace CafeManagementSystem.Services
{
    public static class ApiService
    {
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

        private static string BuildUrl(string endpoint)
            => $"{AppSession.ServerUrl.TrimEnd('/')}/{endpoint.TrimStart('/')}";

        private static async Task<ApiResponse<T>> ParseResponseAsync<T>(HttpResponseMessage resp)
        {
            string raw = await resp.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(raw))
                return ApiResponse<T>.Fail($"Server không phản hồi dữ liệu (HTTP {(int)resp.StatusCode}).");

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

        public static async Task<ApiResponse<T>> GetAsync<T>(string endpoint)
        {
            try
            {
                var resp = await _http.GetAsync(BuildUrl(endpoint));
                return await ParseResponseAsync<T>(resp);
            }
            catch (Exception ex)
            {
                return ApiResponse<T>.Fail($"Không thể kết nối tới Server ({AppSession.ServerUrl}): {ex.Message}");
            }
        }

        public static async Task<ApiResponse<TRes>> PostAsync<TReq, TRes>(string endpoint, TReq payload)
        {
            try
            {
                var resp = await _http.PostAsJsonAsync(BuildUrl(endpoint), payload);
                return await ParseResponseAsync<TRes>(resp);
            }
            catch (Exception ex)
            {
                return ApiResponse<TRes>.Fail($"Không thể kết nối tới Server ({AppSession.ServerUrl}): {ex.Message}");
            }
        }

        public static async Task<ApiResponse<TRes>> PutAsync<TReq, TRes>(string endpoint, TReq payload)
        {
            try
            {
                var resp = await _http.PutAsJsonAsync(BuildUrl(endpoint), payload);
                return await ParseResponseAsync<TRes>(resp);
            }
            catch (Exception ex)
            {
                return ApiResponse<TRes>.Fail($"Không thể kết nối tới Server ({AppSession.ServerUrl}): {ex.Message}");
            }
        }

        public static async Task<ApiResponse<TRes>> DeleteAsync<TRes>(string endpoint)
        {
            try
            {
                var resp = await _http.DeleteAsync(BuildUrl(endpoint));
                return await ParseResponseAsync<TRes>(resp);
            }
            catch (Exception ex)
            {
                return ApiResponse<TRes>.Fail($"Không thể kết nối tới Server ({AppSession.ServerUrl}): {ex.Message}");
            }
        }
    }
}