namespace CafeServer.Services
{
    /// <summary>
    /// Theo dõi trạng thái trực tuyến thời gian thực của nhân viên qua kết nối SignalR và hành động đăng xuất.
    /// </summary>
    public class StaffPresenceRegistry
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, int> _connectionToStaff = new();
        private readonly Dictionary<int, HashSet<string>> _staffConnections = new();

        public bool MarkConnected(int maNV, string connectionId)
        {
            if (maNV <= 0 || string.IsNullOrWhiteSpace(connectionId)) return false;

            lock (_sync)
            {
                if (_connectionToStaff.TryGetValue(connectionId, out int previousMaNV) && previousMaNV != maNV)
                {
                    if (_staffConnections.TryGetValue(previousMaNV, out var prevSet))
                    {
                        prevSet.Remove(connectionId);
                        if (prevSet.Count == 0)
                            _staffConnections.Remove(previousMaNV);
                    }
                }

                _connectionToStaff[connectionId] = maNV;
                if (!_staffConnections.TryGetValue(maNV, out var set))
                {
                    set = new HashSet<string>();
                    _staffConnections[maNV] = set;
                }

                bool wasOffline = set.Count == 0;
                set.Add(connectionId);
                return wasOffline;
            }
        }

        public bool MarkDisconnected(string connectionId, out int maNV)
        {
            maNV = 0;
            if (string.IsNullOrWhiteSpace(connectionId)) return false;

            lock (_sync)
            {
                if (!_connectionToStaff.Remove(connectionId, out maNV)) return false;

                if (_staffConnections.TryGetValue(maNV, out var set))
                {
                    set.Remove(connectionId);
                    if (set.Count == 0)
                    {
                        _staffConnections.Remove(maNV);
                        return true;
                    }
                    return false;
                }

                return true;
            }
        }

        public bool MarkLoggedOut(int maNV, string? connectionId = null, bool forceAll = false)
        {
            if (maNV <= 0) return false;

            lock (_sync)
            {
                if (!string.IsNullOrWhiteSpace(connectionId))
                {
                    if (_connectionToStaff.TryGetValue(connectionId, out int ownerMaNV) && ownerMaNV == maNV)
                        _connectionToStaff.Remove(connectionId);

                    if (_staffConnections.TryGetValue(maNV, out var set))
                    {
                        set.Remove(connectionId);
                        if (set.Count == 0)
                        {
                            _staffConnections.Remove(maNV);
                            return true;
                        }
                        return false;
                    }

                    return true;
                }

                if (forceAll)
                {
                    if (_staffConnections.Remove(maNV, out var removedSet))
                    {
                        foreach (var cid in removedSet)
                            _connectionToStaff.Remove(cid);
                        return true;
                    }
                    return false;
                }

                // connectionId == null && !forceAll: không đá các thiết bị khác đang hoạt động
                return false;
            }
        }

        public List<string> GetConnectionIds(int maNV)
        {
            if (maNV <= 0) return new List<string>();
            lock (_sync)
            {
                return _staffConnections.TryGetValue(maNV, out var set)
                    ? set.ToList()
                    : new List<string>();
            }
        }

        public List<string> RevokeAllConnections(int maNV)
        {
            if (maNV <= 0) return new List<string>();
            lock (_sync)
            {
                if (_staffConnections.Remove(maNV, out var removedSet))
                {
                    foreach (var cid in removedSet)
                        _connectionToStaff.Remove(cid);
                    return removedSet.ToList();
                }
                return new List<string>();
            }
        }

        public bool IsOnline(int maNV)
        {
            lock (_sync)
            {
                return _staffConnections.TryGetValue(maNV, out var set) && set.Count > 0;
            }
        }

        public HashSet<int> GetOnlineStaffIds()
        {
            lock (_sync)
            {
                var result = new HashSet<int>();
                foreach (var kv in _staffConnections)
                {
                    if (kv.Value.Count > 0)
                        result.Add(kv.Key);
                }
                return result;
            }
        }

        public static string ComputeActivityStatus(bool accountActive, bool isOnline, bool isInShift)
        {
            if (!accountActive) return "Đã khóa";
            if (isOnline && isInShift) return "Đang trong ca";
            if (isInShift) return "Đang trong ca (ngoại tuyến)";
            if (isOnline) return "Đang hoạt động";
            return "Không hoạt động";
        }
    }
}
