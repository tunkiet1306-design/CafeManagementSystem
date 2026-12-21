using CafeShared.DTOs;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CafeServer.Services
{
    public class SePayTransactionItem
    {
        public string Id { get; set; } = string.Empty;
        public string TransactionDate { get; set; } = string.Empty;
        public string AccountNumber { get; set; } = string.Empty;
        public decimal AmountIn { get; set; }
        public string TransactionContent { get; set; } = string.Empty;
        public string ReferenceNumber { get; set; } = string.Empty;
    }

    public class SePayService
    {
        private readonly IConfiguration _config;
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly ConcurrentDictionary<string, DateTime> _consumedTransactionIds = new();
        private static readonly ConcurrentDictionary<string, (CheckoutResultDto Receipt, DateTime SavedAt)> _completedReceipts = new();

        public SePayService(IConfiguration config)
        {
            _config = config;
        }

        public bool IsEnabled => _config.GetValue<bool>("SePaySettings:Enabled", false)
                                 && !string.IsNullOrWhiteSpace(ApiToken)
                                 && !string.IsNullOrWhiteSpace(AccountNumber);

        public string BankCode => (_config["SePaySettings:BankCode"] ?? "Sacombank").Trim();
        public string BankBin => (_config["SePaySettings:BankBin"] ?? "970403").Trim();
        public string AccountNumber => (_config["SePaySettings:AccountNumber"] ?? string.Empty).Trim();
        public string AccountName => (_config["SePaySettings:AccountName"] ?? string.Empty).Trim();
        public string ApiToken => (_config["SePaySettings:ApiToken"] ?? string.Empty).Trim();
        public string WebhookApiKey => (_config["SePaySettings:WebhookApiKey"] ?? string.Empty).Trim();
        public int PollIntervalSeconds => Math.Max(2, _config.GetValue<int>("SePaySettings:PollIntervalSeconds", 2));

        // Xác thực header "Authorization: Apikey <key>" do SePay gửi khi cấu hình Webhook trên Internet
        public bool ValidateWebhookApiKey(string? authorizationHeader)
        {
            if (string.IsNullOrWhiteSpace(WebhookApiKey))
                return false;

            if (string.IsNullOrWhiteSpace(authorizationHeader))
                return false;

            string raw = authorizationHeader.Trim();
            string provided = raw;
            if (raw.StartsWith("Apikey ", StringComparison.OrdinalIgnoreCase))
                provided = raw["Apikey ".Length..].Trim();
            else if (raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                provided = raw["Bearer ".Length..].Trim();

            var a = Encoding.UTF8.GetBytes(provided);
            var b = Encoding.UTF8.GetBytes(WebhookApiKey);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        public string GenerateTransferCode(int maBan)
        {
            // Mã ngắn gọn, thuần chữ in hoa + số (không khoảng trắng/ký tự đặc biệt) để mọi ngân hàng giữ nguyên trong nội dung CK
            return $"UITB{maBan:D2}{Random.Shared.Next(10000, 99999)}";
        }

        public string GenerateTransferCodeForOrder(int maHD)
        {
            return $"UITMV{maHD:D4}{Random.Shared.Next(1000, 9999)}";
        }

        public string BuildSePayQrImageUrl(decimal amount, string transferCode)
        {
            long vnd = (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
            string acc = Uri.EscapeDataString(AccountNumber);
            string bank = Uri.EscapeDataString(BankCode);
            string des = Uri.EscapeDataString(transferCode);
            return $"https://qr.sepay.vn/img?acc={acc}&bank={bank}&amount={vnd}&des={des}&template=compact";
        }

        // Sinh chuỗi chuẩn EMVCo VietQR NAPAS 247 cục bộ kèm CRC16-CCITT (fallback nếu không tải được ảnh PNG)
        public string BuildEmvCoVietQrPayload(decimal amount, string transferCode)
        {
            long vnd = (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);
            string beneficiary = Tlv("00", BankBin) + Tlv("01", AccountNumber);
            string merchantInfo = Tlv("00", "A000000727") + Tlv("01", beneficiary) + Tlv("02", "QRIBFTTA");
            string additionalData = Tlv("08", transferCode);

            string payloadWithoutCrc =
                Tlv("00", "01") +
                Tlv("01", "12") +
                Tlv("38", merchantInfo) +
                Tlv("53", "704") +
                (vnd > 0 ? Tlv("54", vnd.ToString(CultureInfo.InvariantCulture)) : string.Empty) +
                Tlv("58", "VN") +
                Tlv("62", additionalData) +
                "6304";

            string crc = ComputeCrc16Ccitt(payloadWithoutCrc);
            return payloadWithoutCrc + crc;
        }

        public async Task<List<SePayTransactionItem>> FetchRecentTransactionsAsync(CancellationToken ct = default)
        {
            var result = new List<SePayTransactionItem>();
            if (!IsEnabled) return result;

            try
            {
                string url = $"https://my.sepay.vn/userapi/transactions/list?account_number={Uri.EscapeDataString(AccountNumber)}&limit=20";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiToken);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[SEPAY] HTTP {(int)resp.StatusCode} khi đọc danh sách giao dịch.");
                    return result;
                }

                string raw = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("transactions", out var txArr) || txArr.ValueKind != JsonValueKind.Array)
                    return result;

                foreach (var el in txArr.EnumerateArray())
                {
                    decimal amountIn = 0;
                    if (el.TryGetProperty("amount_in", out var ai))
                    {
                        if (ai.ValueKind == JsonValueKind.Number)
                            ai.TryGetDecimal(out amountIn);
                        else if (ai.ValueKind == JsonValueKind.String)
                            decimal.TryParse(ai.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out amountIn);
                    }
                    if (amountIn <= 0) continue;

                    result.Add(new SePayTransactionItem
                    {
                        Id = el.TryGetProperty("id", out var idEl) ? (idEl.ToString() ?? string.Empty) : string.Empty,
                        TransactionDate = el.TryGetProperty("transaction_date", out var dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty,
                        AccountNumber = el.TryGetProperty("account_number", out var aEl) ? (aEl.GetString() ?? string.Empty) : string.Empty,
                        AmountIn = amountIn,
                        TransactionContent = el.TryGetProperty("transaction_content", out var cEl) ? (cEl.GetString() ?? string.Empty) : string.Empty,
                        ReferenceNumber = el.TryGetProperty("reference_number", out var rEl) ? (rEl.GetString() ?? string.Empty) : string.Empty
                    });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.WriteLine($"[SEPAY ERROR] {ex.Message}");
            }

            return result;
        }

        public bool AccountNumberMatches(string? incomingAccountNumber)
        {
            if (string.IsNullOrWhiteSpace(AccountNumber))
                return false;

            string expected = NormalizeToken(AccountNumber);
            string actual = NormalizeToken(incomingAccountNumber ?? string.Empty);
            return !string.IsNullOrEmpty(actual) && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        }

        public SePayTransactionItem? FindMatchingTransaction(VnPayPendingSession session, List<SePayTransactionItem> transactions)
        {
            string targetToken = NormalizeToken(session.TxnRef);
            if (string.IsNullOrEmpty(targetToken)) return null;

            foreach (var tx in transactions)
            {
                if (!string.IsNullOrEmpty(tx.Id) && _consumedTransactionIds.ContainsKey(tx.Id))
                    continue;

                if (!string.IsNullOrWhiteSpace(tx.AccountNumber) && !AccountNumberMatches(tx.AccountNumber))
                    continue;

                if (tx.AmountIn < session.ExpectedAmount)
                    continue;

                string normalizedContent = NormalizeToken(tx.TransactionContent);
                if (!normalizedContent.Contains(targetToken, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Bỏ qua giao dịch quá cũ (trước khi tạo phiên QR hơn 15 phút)
                if (DateTime.TryParseExact(tx.TransactionDate, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var txTime))
                {
                    if (txTime < session.CreatedAt.AddMinutes(-15))
                        continue;
                }

                return tx;
            }

            return null;
        }

        public void MarkTransactionConsumed(string? txId)
        {
            if (string.IsNullOrWhiteSpace(txId)) return;
            PruneOldEntries();
            _consumedTransactionIds[txId] = DateTime.UtcNow;
        }

        public void RememberCompletedReceipt(string txnRef, CheckoutResultDto receipt)
        {
            if (string.IsNullOrWhiteSpace(txnRef)) return;
            PruneOldEntries();
            _completedReceipts[txnRef] = (receipt, DateTime.UtcNow);
        }

        public bool TryGetCompletedReceipt(string txnRef, out CheckoutResultDto? receipt)
        {
            if (_completedReceipts.TryGetValue(txnRef, out var entry))
            {
                receipt = entry.Receipt;
                return true;
            }
            receipt = null;
            return false;
        }

        private static void PruneOldEntries()
        {
            if (_consumedTransactionIds.Count > 1000)
            {
                DateTime cutoff = DateTime.UtcNow.AddHours(-24);
                foreach (var kv in _consumedTransactionIds)
                {
                    if (kv.Value < cutoff)
                        _consumedTransactionIds.TryRemove(kv.Key, out _);
                }
            }

            if (_completedReceipts.Count > 1000)
            {
                DateTime cutoff = DateTime.UtcNow.AddHours(-24);
                foreach (var kv in _completedReceipts)
                {
                    if (kv.Value.SavedAt < cutoff)
                        _completedReceipts.TryRemove(kv.Key, out _);
                }
            }
        }

        private static string NormalizeToken(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var sb = new StringBuilder(input.Length);
            foreach (char ch in input)
            {
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToUpperInvariant(ch));
            }
            return sb.ToString();
        }

        private static string Tlv(string tag, string value)
            => $"{tag}{value.Length:D2}{value}";

        private static string ComputeCrc16Ccitt(string data)
        {
            ushort crc = 0xFFFF;
            byte[] bytes = Encoding.ASCII.GetBytes(data);
            foreach (byte b in bytes)
            {
                crc ^= (ushort)(b << 8);
                for (int i = 0; i < 8; i++)
                {
                    if ((crc & 0x8000) != 0)
                        crc = (ushort)((crc << 1) ^ 0x1021);
                    else
                        crc <<= 1;
                }
            }
            return crc.ToString("X4");
        }
    }
}
