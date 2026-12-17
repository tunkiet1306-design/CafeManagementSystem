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
        public DateTime Timestamp { get; init; } = DateTime.Now;
        public string Title { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public NotificationKind Kind { get; init; } = NotificationKind.Info;
        public string? TargetTab { get; init; }
        public bool IsRead { get; set; }
    }

    /// <summary>
    /// Kho thông báo tập trung dạng danh sách cho phiên đăng nhập hiện tại (thay thế các popup MessageBox gây gián đoạn).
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
                // Tránh trùng lặp thông báo giống hệt cả Title và Message bắn liên tiếp trong 2.5 giây
                DateTime now = DateTime.Now;
                bool isDuplicate = _items.Any(x =>
                    (now - x.Timestamp).TotalSeconds <= 2.5 &&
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
            lock (_sync)
            {
                var found = _items.FirstOrDefault(x => x.Id == id);
                if (found != null && !found.IsRead)
                {
                    found.IsRead = true;
                    changed = true;
                }
            }

            if (changed)
                OnNotificationsChanged?.Invoke();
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
                OnNotificationsChanged?.Invoke();
        }

        public static void Clear()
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
    }
}
