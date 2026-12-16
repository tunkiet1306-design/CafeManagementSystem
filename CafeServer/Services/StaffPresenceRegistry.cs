using System.Collections.Concurrent;

namespace CafeServer.Services
{
    /// <summary>
    /// Theo dõi trạng thái trực tuyến thời gian thực của nhân viên qua kết nối SignalR và hành động đăng xuất.
    /// </summary>
    public class StaffPresenceRegistry
    {
        private readonly ConcurrentDictionary<string, int> _connectionToStaff = new();
        private readonly ConcurrentDictionary<int, ConcurrentDictionary<string, byte>> _staffConnections = new();

        public bool MarkConnected(int maNV, string connectionId)
        {
            if (maNV <= 0 || string.IsNullOrWhiteSpace(connectionId)) return false;

            _connectionToStaff[connectionId] = maNV;
            var bag = _staffConnections.GetOrAdd(maNV, _ => new ConcurrentDictionary<string, byte>());
            bool wasOffline = bag.IsEmpty;
            bag[connectionId] = 1;
            return wasOffline;
        }

        public bool MarkDisconnected(string connectionId, out int maNV)
        {
            maNV = 0;
            if (string.IsNullOrWhiteSpace(connectionId)) return false;
            if (!_connectionToStaff.TryRemove(connectionId, out maNV)) return false;

            if (_staffConnections.TryGetValue(maNV, out var bag))
            {
                bag.TryRemove(connectionId, out _);
                if (bag.IsEmpty)
                {
                    _staffConnections.TryRemove(maNV, out _);
                    return true;
                }
                return false;
            }
            return true;
        }

        public bool MarkLoggedOut(int maNV, string? connectionId = null)
        {
            if (maNV <= 0) return false;

            if (!string.IsNullOrWhiteSpace(connectionId))
            {
                _connectionToStaff.TryRemove(connectionId, out _);
                if (_staffConnections.TryGetValue(maNV, out var bag))
                {
                    bag.TryRemove(connectionId, out _);
                    if (bag.IsEmpty)
                    {
                        _staffConnections.TryRemove(maNV, out _);
                        return true;
                    }
                    return false;
                }
                return true;
            }

            // Không truyền connectionId -> đánh dấu toàn bộ kết nối của nhân viên này đã rời hệ thống
            if (_staffConnections.TryRemove(maNV, out var removedBag))
            {
                foreach (var cid in removedBag.Keys)
                    _connectionToStaff.TryRemove(cid, out _);
                return true;
            }

            return false;
        }

        public bool IsOnline(int maNV)
        {
            return _staffConnections.TryGetValue(maNV, out var bag) && !bag.IsEmpty;
        }

        public HashSet<int> GetOnlineStaffIds()
        {
            var result = new HashSet<int>();
            foreach (var kv in _staffConnections)
            {
                if (!kv.Value.IsEmpty)
                    result.Add(kv.Key);
            }
            return result;
        }

        public static string ComputeActivityStatus(bool accountActive, bool isOnline, bool isInShift)
        {
            if (!accountActive) return "Đã khóa";
            if (isOnline && isInShift) return "Đang trong ca";
            if (isOnline) return "Đang hoạt động";
            return "Không hoạt động";
        }
    }
}
