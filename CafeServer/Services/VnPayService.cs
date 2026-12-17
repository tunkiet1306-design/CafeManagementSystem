using CafeShared.DTOs;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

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
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    public class VnPayService
    {
        private readonly IConfiguration _config;
        private readonly IHostEnvironment? _env;
        private static readonly ConcurrentDictionary<string, VnPayPendingSession> _pendingSessions = new();

        public VnPayService(IConfiguration config, IHostEnvironment? env = null)
        {
            _config = config;
            _env = env;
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
        }

        public void RemovePendingSessionsForTable(int maBan)
        {
            foreach (var kv in _pendingSessions.ToArray())
            {
                if (kv.Value.MaBan == maBan)
                    _pendingSessions.TryRemove(kv.Key, out _);
            }
        }

        public bool TryGetPendingSession(string txnRef, out VnPayPendingSession? session)
            => _pendingSessions.TryGetValue(txnRef, out session);

        public bool TryTakePendingSession(string txnRef, out VnPayPendingSession? session)
            => _pendingSessions.TryRemove(txnRef, out session);

        public bool RemovePendingSession(string txnRef)
            => !string.IsNullOrWhiteSpace(txnRef) && _pendingSessions.TryRemove(txnRef.Trim(), out _);

        public void RestorePendingSession(VnPayPendingSession session)
            => _pendingSessions[session.TxnRef] = session;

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
