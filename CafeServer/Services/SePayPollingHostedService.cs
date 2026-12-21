namespace CafeServer.Services
{
    // Dịch vụ nền tự động đối soát biến động số dư ngân hàng qua SePay khi có khách đang quét mã QR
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
                                    var (statusCode, res) = await settlement.SettlePendingSessionAsync(lockedSession, "VietQR", refNo);

                                    if (!res.Success || res.Data == null)
                                    {
                                        Console.WriteLine($"[SEPAY SETTLE ERROR] HTTP {statusCode} | {lockedSession.TxnRef}: {res.Message}");
                                        if (_sessionStore.ShouldRetrySettlement(statusCode, lockedSession))
                                        {
                                            _sessionStore.RestorePendingSession(lockedSession);
                                        }
                                        else
                                        {
                                            _sessionStore.MarkSessionFailed(lockedSession, res.Message);
                                            _sePay.MarkTransactionConsumed(matched.Id);
                                            var notifications = scope.ServiceProvider.GetRequiredService<NotificationStoreService>();
                                            await notifications.SaveAsync(
                                                "QuanLy",
                                                "Cảnh báo đối soát VietQR",
                                                $"Nhận được chuyển khoản +{matched.AmountIn:N0} đ (Mã {lockedSession.TxnRef}, Ref {refNo}) nhưng chốt hóa đơn không thành công: {res.Message}",
                                                "Urgent",
                                                "tables");
                                        }
                                    }
                                    else
                                    {
                                        _sePay.MarkTransactionConsumed(matched.Id);
                                        _sessionStore.MarkSessionCompleted(lockedSession.TxnRef, res.Data);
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
