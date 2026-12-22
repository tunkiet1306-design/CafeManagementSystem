using CafeServer.Data;
using CafeServer.Models;
using CafeShared.DTOs;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CafeServer.Services
{
    public class VnPayPendingSession
    {
        public string TxnRef { get; set; } = string.Empty;
        public string Provider { get; set; } = "VnPay";
        public int? MaBan { get; set; }
        public int? TargetOrderId { get; set; }
        public int? MaNV { get; set; }
        public int? CreatedByCustomerId { get; set; }
        public string? MaKM { get; set; }
        public int DiemSuDung { get; set; }
        public decimal ExpectedAmount { get; set; }
        public List<int>? OrderIds { get; set; }
        public List<SplitBillItemRequest>? SplitItems { get; set; }
        public int RetryCount { get; set; }
        public string? LastError { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    public class VnPayService
    {
        public const int MaxTransientRetries = 3;

        private readonly IConfiguration _config;
        private readonly IHostEnvironment? _env;
        private readonly IServiceScopeFactory? _scopeFactory;
        private static readonly ConcurrentDictionary<string, VnPayPendingSession> _pendingSessions = new();
        private static readonly ConcurrentDictionary<string, (string Error, DateTime FailedAt, VnPayPendingSession Snapshot)> _failedSessions = new();
        private static readonly ConcurrentDictionary<string, (CheckoutResultDto Receipt, DateTime SavedAt)> _completedReceipts = new();
        private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

        public VnPayService(IConfiguration config, IHostEnvironment? env = null, IServiceScopeFactory? scopeFactory = null)
        {
            _config = config;
            _env = env;
            _scopeFactory = scopeFactory;
        }

        public static bool IsTransientFailure(int statusCode) => statusCode >= 500 || statusCode == 408;

        /// <summary>
        /// Quyết định có nên khôi phục phiên để thử lại hay kết thúc lỗi ngay:
        /// - Các lỗi nghiệp vụ 4xx (400/404/409 lệch tiền, đơn đã đổi, voucher hết lượt...) KHÔNG thử lại vô hạn.
        /// - Chỉ cho phép retry tối đa MaxTransientRetries lần với lỗi tạm thời 5xx.
        /// </summary>
        public bool ShouldRetrySettlement(int statusCode, VnPayPendingSession session)
        {
            if (!IsTransientFailure(statusCode))
                return false;

            session.RetryCount++;
            return session.RetryCount < MaxTransientRetries;
        }

        /// <summary>
        /// Khôi phục các phiên QR chờ / đã hoàn tất gần đây từ SQL Server khi server khởi động lại.
        /// </summary>
        public void HydrateFromDatabase()
        {
            if (_scopeFactory == null) return;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();

                DateTime pendingCutoff = DateTime.Now.AddMinutes(-30);
                DateTime completedCutoff = DateTime.Now.AddHours(-24);
                DateTime processingStaleCutoff = DateTime.Now.AddMinutes(-2);

                var rows = db.PhienThanhToanQrs
                    .AsNoTracking()
                    .Where(x =>
                        ((x.Status == "Pending" || x.Status == "Failed") && x.CreatedAt >= pendingCutoff)
                        || (x.Status == "Processing" && x.CreatedAt >= pendingCutoff && x.UpdatedAt <= processingStaleCutoff)
                        || (x.Status == "Completed" && x.UpdatedAt >= completedCutoff))
                    .ToList();

                int restoredPending = 0;
                foreach (var row in rows)
                {
                    if (row.Status == "Completed" && !string.IsNullOrWhiteSpace(row.ReceiptJson))
                    {
                        try
                        {
                            var receipt = JsonSerializer.Deserialize<CheckoutResultDto>(row.ReceiptJson, _jsonOpts);
                            if (receipt != null)
                                _completedReceipts[row.TxnRef] = (receipt, row.UpdatedAt);
                        }
                        catch { }
                        continue;
                    }

                    var session = MapEntityToSession(row);
                    if (row.Status == "Failed")
                    {
                        _failedSessions[row.TxnRef] = (row.LastError ?? "Thanh toán không thể hoàn tất.", row.UpdatedAt, session);
                    }
                    else
                    {
                        _pendingSessions[row.TxnRef] = session;
                        restoredPending++;
                    }
                }

                // Dọn bản ghi cũ > 48 giờ để bảng gọn nhẹ
                DateTime pruneCutoff = DateTime.Now.AddHours(-48);
                db.PhienThanhToanQrs.Where(x => x.CreatedAt < pruneCutoff).ExecuteDelete();

                if (restoredPending > 0)
                    Console.WriteLine($"[QR-STORE] Đã khôi phục {restoredPending} phiên thanh toán QR đang chờ từ SQL Server.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[QR-STORE WARNING] Không thể khôi phục phiên QR từ SQL Server: {ex.Message}");
            }
        }

        private (string TmnCode, string HashSecret, string BaseUrl, string ReturnUrl) ResolveSettings()
        {
            string rawTmn = (_config["VnPaySettings:TmnCode"] ?? string.Empty).Trim();
            string rawSecret = (_config["VnPaySettings:HashSecret"] ?? string.Empty).Trim();
            string rawBase = (_config["VnPaySettings:BaseUrl"] ?? string.Empty).Trim();
            string rawReturn = (_config["VnPaySettings:ReturnUrl"] ?? string.Empty).Trim();

            bool isProd = _env?.IsProduction() == true;
            if (isProd && (string.IsNullOrWhiteSpace(rawTmn) || string.IsNullOrWhiteSpace(rawSecret)))
                throw new InvalidOperationException("Chưa cấu hình VnPaySettings:TmnCode hoặc VnPaySettings:HashSecret cho môi trường Production.");

            return (
                string.IsNullOrWhiteSpace(rawTmn) ? "DEMO_TMN" : rawTmn,
                string.IsNullOrWhiteSpace(rawSecret) ? "DEMO_SECRET_KEY_THE_UIT_COFFEE" : rawSecret,
                string.IsNullOrWhiteSpace(rawBase) ? "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html" : rawBase,
                string.IsNullOrWhiteSpace(rawReturn) ? "http://localhost:5000/api/payment/vnpay-return" : rawReturn
            );
        }

        public bool IsConfiguredForLiveOrSandbox()
        {
            if (_env?.IsProduction() != true) return true;
            return !string.IsNullOrWhiteSpace(_config["VnPaySettings:TmnCode"])
                && !string.IsNullOrWhiteSpace(_config["VnPaySettings:HashSecret"]);
        }

        public (string TxnRef, string PaymentUrl) CreatePaymentUrl(
            VnPayPendingSession session,
            string orderInfo,
            string clientIp = "127.0.0.1")
        {
            CleanupExpiredSessions();

            var (tmnCode, hashSecret, baseUrl, returnUrl) = ResolveSettings();
            session.Provider = "VnPay";

            if (string.IsNullOrWhiteSpace(session.TxnRef))
                session.TxnRef = $"UIT{DateTime.Now:yyyyMMddHHmmss}{Random.Shared.Next(100, 999)}";

            _pendingSessions[session.TxnRef] = session;
            PersistUpsertSession(session, "Pending");

            long amountVnp = (long)Math.Round(session.ExpectedAmount * 100m, MidpointRounding.AwayFromZero);
            string normalizedIp = NormalizeClientIp(clientIp);
            var vnpParams = new SortedDictionary<string, string>(new VnPayOrdinalComparer())
            {
                ["vnp_Version"] = "2.1.0",
                ["vnp_Command"] = "pay",
                ["vnp_TmnCode"] = tmnCode,
                ["vnp_Amount"] = amountVnp.ToString(CultureInfo.InvariantCulture),
                ["vnp_CreateDate"] = DateTime.Now.ToString("yyyyMMddHHmmss"),
                ["vnp_CurrCode"] = "VND",
                ["vnp_IpAddr"] = normalizedIp,
                ["vnp_Locale"] = "vn",
                ["vnp_OrderInfo"] = orderInfo,
                ["vnp_OrderType"] = "other",
                ["vnp_ReturnUrl"] = returnUrl,
                ["vnp_TxnRef"] = session.TxnRef
            };

            string query = BuildQueryString(vnpParams);
            string secureHash = ComputeHmacSha512(hashSecret, query);
            string fullUrl = $"{baseUrl}?{query}&vnp_SecureHash={secureHash}";

            return (session.TxnRef, fullUrl);
        }

        public bool ValidateSignature(IQueryCollection query, out string txnRef, out string responseCode, out string transactionNo)
        {
            txnRef = query["vnp_TxnRef"].ToString();
            responseCode = query["vnp_ResponseCode"].ToString();
            transactionNo = query["vnp_TransactionNo"].ToString();
            string inputHash = query["vnp_SecureHash"].ToString();

            if (string.IsNullOrWhiteSpace(inputHash) || !IsConfiguredForLiveOrSandbox())
                return false;

            var (_, hashSecret, _, _) = ResolveSettings();
            var vnpParams = new SortedDictionary<string, string>(new VnPayOrdinalComparer());

            foreach (var (key, value) in query)
            {
                if (!string.IsNullOrEmpty(key)
                    && key.StartsWith("vnp_", StringComparison.Ordinal)
                    && !key.Equals("vnp_SecureHash", StringComparison.Ordinal)
                    && !key.Equals("vnp_SecureHashType", StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(value))
                {
                    vnpParams[key] = value.ToString();
                }
            }

            string rawData = BuildQueryString(vnpParams);
            string expectedHash = ComputeHmacSha512(hashSecret, rawData);

            byte[] a = Encoding.UTF8.GetBytes(expectedHash.ToLowerInvariant());
            byte[] b = Encoding.UTF8.GetBytes(inputHash.ToLowerInvariant());
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        public void RegisterPendingSession(VnPayPendingSession session)
        {
            CleanupExpiredSessions();
            _pendingSessions[session.TxnRef] = session;
            PersistUpsertSession(session, "Pending");
        }

        public List<VnPayPendingSession> GetAllPendingSessions()
        {
            CleanupExpiredSessions();
            return _pendingSessions.Values.ToList();
        }

        public bool HasPendingSessions => !_pendingSessions.IsEmpty;

        public void TransferPendingSessions(int fromMaBan, int toMaBan)
        {
            foreach (var session in _pendingSessions.Values)
            {
                if (session.MaBan == fromMaBan)
                    session.MaBan = toMaBan;
            }

            RunDbSafe(db =>
            {
                var rows = db.PhienThanhToanQrs
                    .Where(x => x.MaBan == fromMaBan && (x.Status == "Pending" || x.Status == "Processing"))
                    .ToList();
                if (rows.Count == 0) return;
                foreach (var r in rows)
                {
                    r.MaBan = toMaBan;
                    r.UpdatedAt = DateTime.Now;
                }
                db.SaveChanges();
            });
        }

        public void RemovePendingSessionsForTable(int maBan)
        {
            foreach (var kv in _pendingSessions.ToArray())
            {
                if (kv.Value.MaBan == maBan)
                    _pendingSessions.TryRemove(kv.Key, out _);
            }

            RunDbSafe(db =>
            {
                var rows = db.PhienThanhToanQrs
                    .Where(x => x.MaBan == maBan && x.Status == "Pending")
                    .ToList();
                if (rows.Count == 0) return;
                foreach (var r in rows)
                {
                    r.Status = "Cancelled";
                    r.UpdatedAt = DateTime.Now;
                }
                db.SaveChanges();
            });
        }

        public bool TryGetPendingSession(string txnRef, out VnPayPendingSession? session)
            => _pendingSessions.TryGetValue(txnRef, out session);

        public bool TryTakePendingSession(string txnRef, out VnPayPendingSession? session)
        {
            if (_pendingSessions.TryRemove(txnRef, out session))
            {
                UpdateSessionStatusInDb(txnRef, "Processing", session.RetryCount, session.LastError, null);
                return true;
            }
            return false;
        }

        public bool RemovePendingSession(string txnRef)
        {
            if (string.IsNullOrWhiteSpace(txnRef)) return false;
            string code = txnRef.Trim();
            bool removed = _pendingSessions.TryRemove(code, out _);
            _failedSessions.TryRemove(code, out _);
            UpdateSessionStatusInDb(code, "Cancelled", null, null, null);
            return removed;
        }

        public void RestorePendingSession(VnPayPendingSession session)
        {
            _pendingSessions[session.TxnRef] = session;
            PersistUpsertSession(session, "Pending");
        }

        public void MarkSessionFailed(VnPayPendingSession session, string errorMessage)
        {
            string safeErr = string.IsNullOrWhiteSpace(errorMessage)
                ? "Không thể chốt thanh toán cho phiên QR này. Vui lòng tạo lại mã QR mới."
                : errorMessage.Trim();
            if (safeErr.Length > 480) safeErr = safeErr[..480];

            session.LastError = safeErr;
            _pendingSessions.TryRemove(session.TxnRef, out _);
            _failedSessions[session.TxnRef] = (safeErr, DateTime.Now, session);
            PersistUpsertSession(session, "Failed", safeErr);
        }

        public bool TryGetFailedSession(string txnRef, out string? errorMessage, out VnPayPendingSession? snapshot)
        {
            if (_failedSessions.TryGetValue(txnRef, out var entry))
            {
                errorMessage = entry.Error;
                snapshot = entry.Snapshot;
                return true;
            }

            errorMessage = null;
            snapshot = null;
            return false;
        }

        public void MarkSessionCompleted(string txnRef, CheckoutResultDto receipt)
        {
            if (string.IsNullOrWhiteSpace(txnRef)) return;
            _pendingSessions.TryRemove(txnRef, out _);
            _failedSessions.TryRemove(txnRef, out _);
            _completedReceipts[txnRef] = (receipt, DateTime.Now);
            string receiptJson = JsonSerializer.Serialize(receipt);
            UpdateSessionStatusInDb(txnRef, "Completed", null, null, receiptJson);
        }

        public bool TryGetCompletedReceipt(string txnRef, out CheckoutResultDto? receipt)
        {
            if (_completedReceipts.TryGetValue(txnRef, out var entry))
            {
                receipt = entry.Receipt;
                return true;
            }

            CheckoutResultDto? dbReceipt = null;
            RunDbSafe(db =>
            {
                var row = db.PhienThanhToanQrs.AsNoTracking()
                    .FirstOrDefault(x => x.TxnRef == txnRef && x.Status == "Completed" && x.ReceiptJson != null);
                if (row != null && !string.IsNullOrWhiteSpace(row.ReceiptJson))
                {
                    dbReceipt = JsonSerializer.Deserialize<CheckoutResultDto>(row.ReceiptJson, _jsonOpts);
                    if (dbReceipt != null)
                        _completedReceipts[txnRef] = (dbReceipt, row.UpdatedAt);
                }
            });

            if (dbReceipt != null)
            {
                receipt = dbReceipt;
                return true;
            }

            receipt = null;
            return false;
        }

        private void PersistUpsertSession(VnPayPendingSession session, string status, string? lastError = null)
        {
            RunDbSafe(db =>
            {
                var existing = db.PhienThanhToanQrs.FirstOrDefault(x => x.TxnRef == session.TxnRef);
                string? orderIdsJson = session.OrderIds != null ? JsonSerializer.Serialize(session.OrderIds) : null;
                string? splitItemsJson = session.SplitItems != null ? JsonSerializer.Serialize(session.SplitItems) : null;

                if (existing == null)
                {
                    db.PhienThanhToanQrs.Add(new PhienThanhToanQr
                    {
                        TxnRef = session.TxnRef,
                        Provider = session.Provider,
                        MaBan = session.MaBan,
                        TargetOrderId = session.TargetOrderId,
                        MaNV = session.MaNV,
                        CreatedByCustomerId = session.CreatedByCustomerId,
                        MaKM = session.MaKM,
                        DiemSuDung = session.DiemSuDung,
                        ExpectedAmount = session.ExpectedAmount,
                        OrderIdsJson = orderIdsJson,
                        SplitItemsJson = splitItemsJson,
                        Status = status,
                        RetryCount = session.RetryCount,
                        LastError = lastError ?? session.LastError,
                        CreatedAt = session.CreatedAt,
                        UpdatedAt = DateTime.Now
                    });
                }
                else
                {
                    existing.MaBan = session.MaBan;
                    existing.Status = status;
                    existing.RetryCount = session.RetryCount;
                    existing.LastError = lastError ?? session.LastError;
                    existing.UpdatedAt = DateTime.Now;
                }

                db.SaveChanges();
            });
        }

        private void UpdateSessionStatusInDb(string txnRef, string status, int? retryCount, string? lastError, string? receiptJson)
        {
            RunDbSafe(db =>
            {
                var existing = db.PhienThanhToanQrs.FirstOrDefault(x => x.TxnRef == txnRef);
                if (existing == null) return;
                existing.Status = status;
                if (retryCount.HasValue) existing.RetryCount = retryCount.Value;
                if (lastError != null) existing.LastError = lastError;
                if (receiptJson != null) existing.ReceiptJson = receiptJson;
                existing.UpdatedAt = DateTime.Now;
                db.SaveChanges();
            });
        }

        private void RunDbSafe(Action<CafeDbContext> action)
        {
            if (_scopeFactory == null) return;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
                action(db);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[QR-STORE DB SYNC ERROR] {ex.Message}");
            }
        }

        private static VnPayPendingSession MapEntityToSession(PhienThanhToanQr row)
        {
            List<int>? orderIds = null;
            List<SplitBillItemRequest>? splitItems = null;
            if (!string.IsNullOrWhiteSpace(row.OrderIdsJson))
            {
                try { orderIds = JsonSerializer.Deserialize<List<int>>(row.OrderIdsJson, _jsonOpts); }
                catch { }
            }
            if (!string.IsNullOrWhiteSpace(row.SplitItemsJson))
            {
                try { splitItems = JsonSerializer.Deserialize<List<SplitBillItemRequest>>(row.SplitItemsJson, _jsonOpts); }
                catch { }
            }

            return new VnPayPendingSession
            {
                TxnRef = row.TxnRef,
                Provider = row.Provider,
                MaBan = row.MaBan,
                TargetOrderId = row.TargetOrderId,
                MaNV = row.MaNV,
                CreatedByCustomerId = row.CreatedByCustomerId,
                MaKM = row.MaKM,
                DiemSuDung = row.DiemSuDung,
                ExpectedAmount = row.ExpectedAmount,
                OrderIds = orderIds,
                SplitItems = splitItems,
                RetryCount = row.RetryCount,
                LastError = row.LastError,
                CreatedAt = row.CreatedAt
            };
        }

        private static string BuildQueryString(SortedDictionary<string, string> parameters)
        {
            var sb = new StringBuilder();
            foreach (var (key, value) in parameters)
            {
                if (string.IsNullOrEmpty(value)) continue;
                if (sb.Length > 0) sb.Append('&');
                sb.Append(WebUtility.UrlEncode(key));
                sb.Append('=');
                sb.Append(WebUtility.UrlEncode(value));
            }
            return sb.ToString();
        }

        private static string ComputeHmacSha512(string key, string data)
        {
            byte[] keyBytes = Encoding.UTF8.GetBytes(key);
            byte[] dataBytes = Encoding.UTF8.GetBytes(data);
            using var hmac = new HMACSHA512(keyBytes);
            byte[] hash = hmac.ComputeHash(dataBytes);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static void CleanupExpiredSessions()
        {
            DateTime cutoff = DateTime.Now.AddMinutes(-30);
            foreach (var kvp in _pendingSessions)
            {
                if (kvp.Value.CreatedAt < cutoff)
                    _pendingSessions.TryRemove(kvp.Key, out _);
            }

            foreach (var kvp in _failedSessions)
            {
                if (kvp.Value.FailedAt < cutoff)
                    _failedSessions.TryRemove(kvp.Key, out _);
            }

            if (_completedReceipts.Count > 500)
            {
                DateTime completedCutoff = DateTime.Now.AddHours(-24);
                foreach (var kvp in _completedReceipts)
                {
                    if (kvp.Value.SavedAt < completedCutoff)
                        _completedReceipts.TryRemove(kvp.Key, out _);
                }
            }
        }

        private static string NormalizeClientIp(string? clientIp)
        {
            if (string.IsNullOrWhiteSpace(clientIp) || clientIp == "::1")
                return "127.0.0.1";

            if (IPAddress.TryParse(clientIp, out var ip))
            {
                if (ip.IsIPv4MappedToIPv6)
                    return ip.MapToIPv4().ToString();
                if (IPAddress.IsLoopback(ip))
                    return "127.0.0.1";
                return ip.ToString();
            }

            return "127.0.0.1";
        }

        private sealed class VnPayOrdinalComparer : IComparer<string>
        {
            public int Compare(string? x, string? y)
                => CompareInfo.GetCompareInfo("en-US").Compare(x, y, CompareOptions.Ordinal);
        }
    }
}
