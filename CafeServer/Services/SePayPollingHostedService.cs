namespace CafeServer.Services
{
    // Dịch vụ nền tự động đối soát biến động số dư Sacombank qua SePay mỗi 2 giây khi có khách đang quét mã QR
    public class SePayPollingHostedService : BackgroundService
    {
        private readonly VnPayService _sessionStore;
        private readonly SePayService _sePay;
        private readonly IServiceScopeFactory _scopeFactory;

        public SePayPollingHostedService(
            VnPayService sessionStore,
            SePayService sePay,
            IServiceScopeFactory scopeFactory)
        {
            _sessionStore = sessionStore;
            _sePay = sePay;
            _scopeFactory = scopeFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (_sePay.IsEnabled && _sessionStore.HasPendingSessions)
                    {
                        var pending = _sessionStore.GetAllPendingSessions()
                            .Where(s => s.Provider == "SePay")
                            .ToList();
                        if (pending.Count > 0)
                        {
                            var transactions = await _sePay.FetchRecentTransactionsAsync(stoppingToken);
                            if (transactions.Count > 0)
                            {
                                foreach (var session in pending)
                                {
                                    var matched = _sePay.FindMatchingTransaction(session, transactions);
                                    if (matched == null) continue;

                                    // Lấy phiên theo kiểu atomic để đảm bảo chỉ chốt hóa đơn đúng 1 lần
                                    if (!_sessionStore.TryTakePendingSession(session.TxnRef, out var lockedSession) || lockedSession == null)
                                        continue;

                                    string refNo = string.IsNullOrWhiteSpace(matched.ReferenceNumber) ? matched.Id : matched.ReferenceNumber;

                                    Console.WriteLine($"[SEPAY AUTO-MATCH] Bàn {lockedSession.MaBan} | Mã {lockedSession.TxnRef} | +{matched.AmountIn:N0} đ | Ref={refNo}");

                                    using var scope = _scopeFactory.CreateScope();
                                    var settlement = scope.ServiceProvider.GetRequiredService<PaymentSettlementService>();
                                    var (_, res) = await settlement.SettlePendingSessionAsync(lockedSession, "VietQR", refNo);

                                    if (!res.Success)
                                    {
                                        Console.WriteLine($"[SEPAY SETTLE ERROR] {res.Message}");
                                        _sessionStore.RestorePendingSession(lockedSession);
                                    }
                                    else
                                    {
                                        _sePay.MarkTransactionConsumed(matched.Id);
                                        Console.WriteLine($"[SEPAY SETTLED] {res.Message}");
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.WriteLine($"[SEPAY MONITOR ERROR] {ex.Message}");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(_sePay.PollIntervalSeconds), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }
}
