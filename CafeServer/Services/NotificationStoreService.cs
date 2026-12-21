using CafeServer.Data;
using CafeServer.Models;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Services
{
    /// <summary>
    /// Lưu lịch sử thông báo xuống SQL Server theo vai trò hoặc khách hàng cụ thể
    /// để phục hồi lại khi đăng nhập lại / chuyển ca.
    /// </summary>
    public class NotificationStoreService
    {
        private readonly CafeDbContext _db;

        public NotificationStoreService(CafeDbContext db)
        {
            _db = db;
        }

        public async Task SaveAsync(
            string targetScope,
            string title,
            string message,
            string kind = "Info",
            string? targetTab = null,
            int? targetUserId = null)
        {
            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(message))
                return;

            string safeTitle = (title ?? string.Empty).Trim();
            if (safeTitle.Length > 160) safeTitle = safeTitle[..160];

            string safeMsg = (message ?? string.Empty).Trim();
            if (safeMsg.Length > 500) safeMsg = safeMsg[..500];

            string normalizedScope = NormalizeScope(targetScope);

            try
            {
                _db.ThongBaos.Add(new ThongBao
                {
                    TargetScope = normalizedScope,
                    TargetUserId = targetUserId,
                    Title = string.IsNullOrEmpty(safeTitle) ? "Thông báo" : safeTitle,
                    Message = safeMsg,
                    Kind = kind,
                    TargetTab = targetTab,
                    CreatedAt = DateTime.Now
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NOTIFICATION STORE ERROR] {ex.Message}");
            }
        }

        private static string NormalizeScope(string? scope)
        {
            return (scope ?? string.Empty).Trim() switch
            {
                "Group_QuanLy" => "QuanLy",
                "Group_KDS" => "KDS",
                "Group_KhachHang" => "Customer",
                var s when !string.IsNullOrEmpty(s) => s,
                _ => "QuanLy"
            };
        }
    }
}
