using CafeServer.Data;
using CafeShared.Constants;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;

namespace CafeServer.Services
{
    public sealed class TableSessionInfo
    {
        public int PrimaryCustomerId { get; set; }
        public DateTime StartedAt { get; set; }
        public ConcurrentDictionary<int, byte> Owners { get; } = new();

        public TableSessionInfo(int primaryCustomerId, DateTime startedAt)
        {
            PrimaryCustomerId = primaryCustomerId;
            StartedAt = startedAt;
            if (primaryCustomerId > 0)
                Owners[primaryCustomerId] = 1;
        }
    }

    /// <summary>
    /// Theo dõi phiên ngồi tại bàn của Khách hàng (hỗ trợ nhiều khách sau khi gộp bàn)
    /// để chống IDOR và cô lập lịch sử đơn hủy theo từng phiên ngồi.
    /// </summary>
    public class TableSessionRegistry
    {
        private readonly ConcurrentDictionary<int, TableSessionInfo> _sessions = new();

        public void SetOwner(int maBan, int customerId, bool preserveExistingStart = true)
        {
            if (customerId <= 0) return;

            _sessions.AddOrUpdate(
                maBan,
                _ => new TableSessionInfo(customerId, DateTime.UtcNow),
                (_, existing) =>
                {
                    if (preserveExistingStart)
                    {
                        existing.Owners[customerId] = 1;
                        if (existing.PrimaryCustomerId <= 0)
                            existing.PrimaryCustomerId = customerId;
                        return existing;
                    }

                    return new TableSessionInfo(customerId, DateTime.UtcNow);
                });
        }

        public int? GetOwner(int maBan)
            => _sessions.TryGetValue(maBan, out var info) ? info.PrimaryCustomerId : null;

        public DateTime? GetSessionStart(int maBan)
            => _sessions.TryGetValue(maBan, out var info) ? info.StartedAt : null;

        public void TransferOwner(int fromMaBan, int toMaBan, bool isMerge)
        {
            if (!_sessions.TryRemove(fromMaBan, out var fromSession))
                return;

            if (!isMerge)
            {
                _sessions[toMaBan] = fromSession;
                return;
            }

            _sessions.AddOrUpdate(
                toMaBan,
                _ => fromSession,
                (_, targetSession) =>
                {
                    foreach (int ownerId in fromSession.Owners.Keys)
                        targetSession.Owners[ownerId] = 1;
                    if (fromSession.StartedAt < targetSession.StartedAt)
                        targetSession.StartedAt = fromSession.StartedAt;
                    return targetSession;
                });
        }

        public void RemoveTable(int maBan)
            => _sessions.TryRemove(maBan, out _);

        public async Task<bool> IsTableOwnedByCustomerAsync(CafeDbContext db, int maBan, int customerId)
        {
            if (customerId <= 0) return false;

            if (_sessions.TryGetValue(maBan, out var session) && session.Owners.ContainsKey(customerId))
                return true;

            var activeCustomerIds = await db.HoaDons
                .Where(h => h.MaBan == maBan
                            && h.MaKH != null
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .Select(h => h.MaKH!.Value)
                .Distinct()
                .ToListAsync();

            if (activeCustomerIds.Count > 0)
            {
                foreach (int id in activeCustomerIds)
                    SetOwner(maBan, id, preserveExistingStart: true);
            }

            return activeCustomerIds.Contains(customerId);
        }

        public async Task<bool> HasDifferentOwnerAsync(CafeDbContext db, int maBan, int customerId)
        {
            if (_sessions.TryGetValue(maBan, out var session))
            {
                if (session.Owners.ContainsKey(customerId))
                    return false;
                if (!session.Owners.IsEmpty)
                    return true;
            }

            var activeCustomerIds = await db.HoaDons
                .Where(h => h.MaBan == maBan
                            && h.MaKH != null
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .Select(h => h.MaKH!.Value)
                .Distinct()
                .ToListAsync();

            if (activeCustomerIds.Count == 0)
                return false;

            foreach (int id in activeCustomerIds)
                SetOwner(maBan, id, preserveExistingStart: true);

            return !activeCustomerIds.Contains(customerId);
        }
    }
}
