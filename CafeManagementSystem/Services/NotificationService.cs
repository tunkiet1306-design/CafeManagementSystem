using CafeShared.DTOs;
using System.Media;

namespace CafeManagementSystem.Services
{
    public enum NotificationKind
    {
        Info,
        Success,
        Warning,
        Urgent
    }

    public sealed class AppNotificationItem
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public int? DbId { get; init; }
        public DateTime Timestamp { get; init; } = DateTime.Now;
        public string Title { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public NotificationKind Kind { get; init; } = NotificationKind.Info;
        public string? TargetTab { get; init; }
        public bool IsRead { get; set; }
    }

    /// <summary>
    /// Kho thông báo tập trung cho phiên đăng nhập hiện tại, tự động đồng bộ lịch sử từ Server.
    /// </summary>
    public static class NotificationService
    {
        private const int MaxItems = 80;
        private static readonly object _sync = new();
        private static readonly List<AppNotificationItem> _items = new();

        public static event Action<AppNotificationItem>? OnNotificationAdded;
        public static event Action? OnNotificationsChanged;

        public static int UnreadCount
        {
            get
            {
                lock (_sync)
                    return _items.Count(x => !x.IsRead);
            }
        }

        public static List<AppNotificationItem> GetAll()
        {
            lock (_sync)
                return _items.ToList();
        }

        private static NotificationKind ParseKind(string? kind) => kind switch
        {
            "Success" => NotificationKind.Success,
            "Warning" => NotificationKind.Warning,
            "Urgent" => NotificationKind.Urgent,
            _ => NotificationKind.Info
        };

        /// <summary>
        /// Tải lịch sử thông báo cũ đã lưu trên Server theo tài khoản/vai trò hiện tại.
        /// </summary>
        public static async Task LoadHistoryAsync(int limit = MaxItems)
        {
            if (string.IsNullOrWhiteSpace(AppSession.AccessToken))
                return;

            try
            {
                var res = await ApiService.GetAsync<List<NotificationHistoryDto>>($"api/notifications/history?limit={limit}");
                if (!res.Success || res.Data == null)
                    return;

                var dbItems = res.Data
                    .Select(d => new AppNotificationItem
                    {
                        DbId = d.MaTB,
                        Timestamp = d.CreatedAt,
                        Title = string.IsNullOrWhiteSpace(d.Title) ? "Thông báo" : d.Title.Trim(),
                        Message = (d.Message ?? string.Empty).Trim(),
                        Kind = ParseKind(d.Kind),
                        TargetTab = d.TargetTab,
                        IsRead = d.IsRead
                    })
                    .ToList();

                lock (_sync)
                {
                    var localOnly = _items
                        .Where(local => local.DbId == null && !dbItems.Any(db =>
                            Math.Abs((db.Timestamp - local.Timestamp).TotalSeconds) <= 15 &&
                            string.Equals(db.Title, local.Title, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(db.Message, local.Message, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                    _items.Clear();
                    _items.AddRange(localOnly);
                    _items.AddRange(dbItems);
                    _items.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
                    if (_items.Count > MaxItems)
                        _items.RemoveRange(MaxItems, _items.Count - MaxItems);
                }

                OnNotificationsChanged?.Invoke();
            }
            catch
            {
                // Giữ ổn định UI khi mất kết nối tạm thời
            }
        }

        public static void Push(
            string title,
            string message,
            NotificationKind kind = NotificationKind.Info,
            string? targetTab = null,
            bool playSound = false)
        {
            string cleanTitle = (title ?? string.Empty).Trim();
            string cleanMsg = (message ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanTitle) && string.IsNullOrEmpty(cleanMsg)) return;

            string effectiveTitle = string.IsNullOrEmpty(cleanTitle) ? "Thông báo" : cleanTitle;

            AppNotificationItem item;
            lock (_sync)
            {
                DateTime now = DateTime.Now;
                bool isDuplicate = _items.Any(x =>
                    Math.Abs((now - x.Timestamp).TotalSeconds) <= 2.5 &&
                    string.Equals(x.Title, effectiveTitle, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(x.Message, cleanMsg, StringComparison.OrdinalIgnoreCase));
                if (isDuplicate) return;

                item = new AppNotificationItem
                {
                    Title = effectiveTitle,
                    Message = cleanMsg,
                    Kind = kind,
                    TargetTab = targetTab,
                    IsRead = false
                };

                _items.Insert(0, item);
                if (_items.Count > MaxItems)
                    _items.RemoveRange(MaxItems, _items.Count - MaxItems);
            }

            if (playSound)
            {
                try { SystemSounds.Asterisk.Play(); }
                catch { }
            }

            OnNotificationAdded?.Invoke(item);
            OnNotificationsChanged?.Invoke();
        }

        public static void MarkRead(Guid id)
        {
            bool changed = false;
            int? dbId = null;
            string title = string.Empty;
            string message = string.Empty;
            lock (_sync)
            {
                var found = _items.FirstOrDefault(x => x.Id == id);
                if (found != null && !found.IsRead)
                {
                    found.IsRead = true;
                    dbId = found.DbId;
                    title = found.Title;
                    message = found.Message;
                    changed = true;
                }
            }

            if (changed)
            {
                OnNotificationsChanged?.Invoke();
                if (!string.IsNullOrWhiteSpace(AppSession.AccessToken))
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            int? targetId = dbId;
                            if (!targetId.HasValue)
                            {
                                var hist = await ApiService.GetAsync<List<NotificationHistoryDto>>("api/notifications/history?limit=15");
                                if (hist.Success && hist.Data != null)
                                {
                                    targetId = hist.Data
                                        .FirstOrDefault(d => !d.IsRead
                                            && string.Equals(d.Title.Trim(), title, StringComparison.OrdinalIgnoreCase)
                                            && string.Equals(d.Message.Trim(), message, StringComparison.OrdinalIgnoreCase))
                                        ?.MaTB;
                                }
                            }
                            if (targetId.HasValue)
                                await ApiService.PostAsync<object, bool>($"api/notifications/{targetId.Value}/read", new { });
                        }
                        catch { }
                    });
                }
            }
        }

        public static void MarkAllRead()
        {
            bool changed = false;
            lock (_sync)
            {
                foreach (var it in _items)
                {
                    if (!it.IsRead)
                    {
                        it.IsRead = true;
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                OnNotificationsChanged?.Invoke();
                if (!string.IsNullOrWhiteSpace(AppSession.AccessToken))
                {
                    _ = Task.Run(async () =>
                    {
                        try { await ApiService.PostAsync<object, bool>("api/notifications/read-all", new { }); }
                        catch { }
                    });
                }
            }
        }

        /// <summary>
        /// Chỉ xóa bộ nhớ cục bộ khi đăng xuất để không làm mất lịch sử trên Server.
        /// </summary>
        public static void ClearLocal()
        {
            bool hadAny;
            lock (_sync)
            {
                hadAny = _items.Count > 0;
                _items.Clear();
            }

            if (hadAny)
                OnNotificationsChanged?.Invoke();
        }

        public static void Clear(bool syncServer = false)
        {
            ClearLocal();
            if (syncServer && !string.IsNullOrWhiteSpace(AppSession.AccessToken))
            {
                _ = Task.Run(async () =>
                {
                    try { await ApiService.PostAsync<object, bool>("api/notifications/clear", new { }); }
                    catch { }
                });
            }
        }
    }
}
