using CafeServer.Data;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class PaymentController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly VnPayService _vnPay;
        private readonly SePayService _sePay;
        private readonly PaymentSettlementService _settlement;

        public PaymentController(
            CafeDbContext db,
            VnPayService vnPay,
            SePayService sePay,
            PaymentSettlementService settlement)
        {
            _db = db;
            _vnPay = vnPay;
            _sePay = sePay;
            _settlement = settlement;
        }

        // UC14: Lấy bảng tổng hợp hóa đơn hiện tại của bàn (gom đơn DangPhaChe & DaHoanThanh)
        [HttpGet("bill-by-table/{maBan}")]
        public async Task<IActionResult> GetBillByTable(int maBan)
        {
            var table = await _db.Bans.FindAsync(maBan);
            if (table == null)
                return NotFound(ApiResponse<BillSummaryDto>.Fail("Không tìm thấy bàn."));

            var activeOrders = await _db.HoaDons
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .Where(h => h.MaBan == maBan
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .OrderBy(h => h.NgayLap)
                .ToListAsync();

            if (activeOrders.Count == 0)
                return BadRequest(ApiResponse<BillSummaryDto>.Fail($"{table.TenBan} hiện chưa có đơn hàng nào cần thanh toán."));

            var pendingApproval = activeOrders.Where(h => h.TrangThaiDon == OrderStatus.ChoXacNhan).Select(h => $"#{h.MaHD}").ToList();
            if (pendingApproval.Count > 0)
            {
                return Conflict(ApiResponse<BillSummaryDto>.Fail(
                    $"{table.TenBan} vẫn còn đơn {string.Join(", ", pendingApproval)} ở trạng thái Chờ xác nhận. " +
                    "Vui lòng duyệt hoặc hủy đơn chờ tại Quầy trước khi thanh toán!"));
            }

            var customer = activeOrders.Select(h => h.KhachHang).FirstOrDefault(k => k != null);
            var items = activeOrders
                .SelectMany(h => h.ChiTietHoaDons)
                .Select(c => new BillLineItemDto
                {
                    MaCTHD = c.MaCTHD,
                    MaHD = c.MaHD,
                    MaMon = c.MaMon,
                    TenMon = c.MonAn?.TenMon ?? $"Món #{c.MaMon}",
                    SoLuong = c.SoLuong,
                    DonGia = c.DonGia,
                    GiaTopping = c.GiaTopping,
                    GhiChu = c.GhiChu
                })
                .ToList();

            var summary = new BillSummaryDto
            {
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                TrangThaiBan = table.TrangThai,
                MaKH = customer?.MaKH,
                TenKH = customer?.TenKH ?? "Khách lẻ",
                SDT = customer?.SDT,
                DiemTichLuy = customer?.DiemTichLuy ?? 0,
                HangThanhVien = customer?.HangThanhVien ?? "Khách lẻ",
                OrderIds = activeOrders.Select(o => o.MaHD).ToList(),
                Items = items,
                TamTinh = items.Sum(i => i.ThanhTien)
            };

            return Ok(ApiResponse<BillSummaryDto>.Ok(summary));
        }

        // UC15: Kiểm tra mã khuyến mãi (Voucher)
        [HttpPost("validate-voucher")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> ValidateVoucher([FromBody] ApplyVoucherRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.MaKM))
                return BadRequest(ApiResponse<ApplyVoucherResponse>.Fail("Vui lòng nhập mã khuyến mãi."));

            if (req.TongTien <= 0)
                return BadRequest(ApiResponse<ApplyVoucherResponse>.Fail("Tổng đơn hàng không hợp lệ."));

            var (ok, msg, km, discountAmount) = await _settlement.ValidateVoucherInternalAsync(req.MaKM, req.TongTien);
            if (!ok || km == null)
                return BadRequest(ApiResponse<ApplyVoucherResponse>.Fail(msg));

            return Ok(ApiResponse<ApplyVoucherResponse>.Ok(new ApplyVoucherResponse
            {
                MaKM = km.MaKM,
                TenKM = km.TenKM,
                PhanTramGiam = km.PhanTramGiam,
                DonToiThieu = km.DonToiThieu,
                SoTienGiam = discountAmount,
                TongSauGiam = Math.Max(0m, req.TongTien - discountAmount)
            }, $"Áp dụng mã {km.MaKM} (-{km.PhanTramGiam}%) thành công!"));
        }

        // UC14: Thanh toán tiền mặt toàn bàn
        [HttpPost("checkout-cash")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> CheckoutCash([FromBody] CheckoutRequest req)
        {
            var (status, response) = await _settlement.ExecuteFullTableCheckoutAsync(
                req.MaBan,
                req.MaNV,
                req.MaKM,
                req.DiemSuDung,
                "TienMat",
                null,
                req.TienKhachDua);

            return StatusCode(status, response);
        }

        // UC08/UC14: Tạo mã VietQR động chuẩn NAPAS 247 (SePay tự động đối soát) hoặc VNPAY Sandbox
        [HttpPost("create-vnpay")]
        [HttpPost("create-vnpay-url")]
        [HttpPost("create-vietqr")]
        public async Task<IActionResult> CreateQrPayment([FromBody] VnPayCreateRequest req)
        {
            var table = await _db.Bans.FindAsync(req.MaBan);
            if (table == null)
                return NotFound(ApiResponse<VnPayCreateResponse>.Fail("Không tìm thấy bàn."));

            var activeOrders = await _db.HoaDons
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .Where(h => h.MaBan == req.MaBan
                            && h.TrangThaiDon != OrderStatus.DaThanhToan
                            && h.TrangThaiDon != OrderStatus.DaHuy)
                .ToListAsync();

            if (activeOrders.Count == 0)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail("Bàn không có đơn hàng cần thanh toán."));

            if (activeOrders.Any(h => h.TrangThaiDon == OrderStatus.ChoXacNhan))
                return Conflict(ApiResponse<VnPayCreateResponse>.Fail("Bàn còn đơn Chờ xác nhận. Vui lòng duyệt/hủy đơn chờ trước!"));

            decimal tamTinh;
            if (req.SplitItems != null && req.SplitItems.Count > 0)
            {
                var (splitOk, splitErr, _, splitAmount) = PaymentSettlementService.ResolveSplitItems(table.TenBan, activeOrders, req.SplitItems);
                if (!splitOk)
                    return BadRequest(ApiResponse<VnPayCreateResponse>.Fail(splitErr));
                tamTinh = splitAmount;
            }
            else
            {
                tamTinh = activeOrders.SelectMany(h => h.ChiTietHoaDons).Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
            }

            var customer = activeOrders.Select(h => h.KhachHang).FirstOrDefault(k => k != null);
            var (calcOk, calcErr, _, _, _, _, tongThanhToan) =
                await _settlement.CalculateDiscountsAsync(tamTinh, req.MaKM, req.DiemSuDung, customer);

            if (!calcOk)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail(calcErr));

            if (tongThanhToan <= 0)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail("Số tiền thanh toán sau giảm giá bằng 0đ, vui lòng chọn thanh toán Tiền mặt."));

            var session = new VnPayPendingSession
            {
                MaBan = req.MaBan,
                MaNV = req.MaNV,
                MaKM = string.IsNullOrWhiteSpace(req.MaKM) ? null : req.MaKM.Trim().ToUpperInvariant(),
                DiemSuDung = req.DiemSuDung,
                ExpectedAmount = tongThanhToan,
                SplitItems = req.SplitItems,
                CreatedAt = DateTime.Now
            };

            if (_sePay.IsEnabled)
            {
                session.TxnRef = _sePay.GenerateTransferCode(req.MaBan);
                _vnPay.RegisterPendingSession(session);

                string qrImageUrl = _sePay.BuildSePayQrImageUrl(tongThanhToan, session.TxnRef);
                string emvQr = _sePay.BuildEmvCoVietQrPayload(tongThanhToan, session.TxnRef);

                Console.WriteLine($"[VIETQR] Đã tạo mã QR {_sePay.BankCode} ({_sePay.AccountNumber}) | Bàn {req.MaBan} | {tongThanhToan:N0} đ | Nội dung: {session.TxnRef}");

                return Ok(ApiResponse<VnPayCreateResponse>.Ok(new VnPayCreateResponse
                {
                    TxnRef = session.TxnRef,
                    PaymentUrl = qrImageUrl,
                    QrContent = emvQr,
                    QrImageUrl = qrImageUrl,
                    BankName = _sePay.BankCode,
                    AccountNumber = _sePay.AccountNumber,
                    AccountName = _sePay.AccountName,
                    SoTienThanhToan = tongThanhToan,
                    OrderInfo = session.TxnRef,
                    AutoCheckEnabled = true
                }, $"Đã tạo mã VietQR {_sePay.BankCode} — Hệ thống đang tự động theo dõi chuyển khoản!"));
            }

            // Fallback sang VNPAY Sandbox nếu tắt SePay
            string clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
            string orderInfo = $"Thanh toan ban {req.MaBan} The UIT Coffee";
            var (txnRef, paymentUrl) = _vnPay.CreatePaymentUrl(session, orderInfo, clientIp);

            return Ok(ApiResponse<VnPayCreateResponse>.Ok(new VnPayCreateResponse
            {
                TxnRef = txnRef,
                PaymentUrl = paymentUrl,
                QrContent = paymentUrl,
                SoTienThanhToan = tongThanhToan,
                OrderInfo = orderInfo,
                AutoCheckEnabled = false
            }, "Đã tạo mã thanh toán VNPAY QR."));
        }

        // Client kiểm tra trạng thái thanh toán (bổ trợ cho SignalR để luôn tự động chuyển màn hình Thành công)
        [HttpGet("check-status/{txnRef}")]
        public async Task<IActionResult> CheckPaymentStatus(string txnRef)
        {
            if (string.IsNullOrWhiteSpace(txnRef))
                return BadRequest(ApiResponse<PaymentStatusCheckDto>.Fail("Mã giao dịch không hợp lệ."));

            string code = txnRef.Trim();

            if (_sePay.TryGetCompletedReceipt(code, out var doneReceipt) && doneReceipt != null)
            {
                return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
                {
                    TxnRef = code,
                    IsPaid = true,
                    StatusMessage = "Thanh toán chuyển khoản đã được xác nhận thành công!",
                    Receipt = doneReceipt
                }));
            }

            if (_sePay.IsEnabled && _vnPay.TryGetPendingSession(code, out var pending) && pending != null)
            {
                var transactions = await _sePay.FetchRecentTransactionsAsync();
                var matched = _sePay.FindMatchingTransaction(pending, transactions);
                if (matched != null && _vnPay.TryTakePendingSession(code, out var lockedSession) && lockedSession != null)
                {
                    _sePay.MarkTransactionConsumed(matched.Id);
                    string refNo = string.IsNullOrWhiteSpace(matched.ReferenceNumber) ? matched.Id : matched.ReferenceNumber;
                    var (_, res) = await _settlement.SettlePendingSessionAsync(lockedSession, "VietQR", refNo);
                    if (res.Success && res.Data != null)
                    {
                        return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
                        {
                            TxnRef = code,
                            IsPaid = true,
                            StatusMessage = res.Message,
                            Receipt = res.Data
                        }));
                    }
                    _vnPay.RestorePendingSession(lockedSession);
                }
            }

            return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
            {
                TxnRef = code,
                IsPaid = false,
                StatusMessage = "Đang chờ khách hàng hoàn tất chuyển khoản..."
            }));
        }

        // SePay Webhook (dùng thêm nếu triển khai Server ra Internet / Render / Railway)
        [HttpPost("sepay-webhook")]
        [AllowAnonymous]
        public async Task<IActionResult> SePayWebhook([FromBody] JsonElement payload)
        {
            if (!_sePay.ValidateWebhookApiKey(Request.Headers.Authorization.ToString()))
            {
                return Unauthorized(new { success = false, message = "SePay Webhook API Key không hợp lệ." });
            }

            try
            {
                string transferType = payload.TryGetProperty("transferType", out var tt) ? (tt.GetString() ?? "") : "in";
                if (!transferType.Equals("in", StringComparison.OrdinalIgnoreCase))
                    return Ok(new { success = true });

                decimal amount = payload.TryGetProperty("transferAmount", out var ta) && ta.TryGetDecimal(out var d) ? d : 0m;
                string content = payload.TryGetProperty("content", out var ct) ? (ct.GetString() ?? "") : "";
                string refNo = payload.TryGetProperty("referenceCode", out var rc) ? (rc.GetString() ?? "") : "";
                string txId = payload.TryGetProperty("id", out var idEl) ? idEl.ToString() : "";

                if (amount <= 0 || string.IsNullOrWhiteSpace(content))
                    return Ok(new { success = true });

                var tx = new SePayTransactionItem
                {
                    Id = txId,
                    AmountIn = amount,
                    TransactionContent = content,
                    ReferenceNumber = refNo,
                    TransactionDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                foreach (var session in _vnPay.GetAllPendingSessions())
                {
                    if (_sePay.FindMatchingTransaction(session, new List<SePayTransactionItem> { tx }) == null)
                        continue;

                    if (_vnPay.TryTakePendingSession(session.TxnRef, out var locked) && locked != null)
                    {
                        _sePay.MarkTransactionConsumed(txId);
                        await _settlement.SettlePendingSessionAsync(locked, "VietQR", string.IsNullOrWhiteSpace(refNo) ? txId : refNo);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SEPAY WEBHOOK ERROR] {ex.Message}");
            }

            return Ok(new { success = true });
        }

        // Callback từ VNPAY Sandbox (trả HTML hiển thị trên trình duyệt & bắn SignalR về WinForms)
        [HttpGet("vnpay-return")]
        [AllowAnonymous]
        public async Task<IActionResult> VnPayReturn()
        {
            if (!_vnPay.ValidateSignature(Request.Query, out string txnRef, out string responseCode, out string transactionNo))
                return Content(BuildReturnHtml(false, "Chữ ký bảo mật VNPAY (vnp_SecureHash) không hợp lệ.", txnRef, 0), "text/html; charset=utf-8");

            if (responseCode != "00")
                return Content(BuildReturnHtml(false, $"Giao dịch bị hủy hoặc thất bại (Mã lỗi VNPAY: {responseCode}).", txnRef, 0), "text/html; charset=utf-8");

            if (!_vnPay.TryTakePendingSession(txnRef, out var session) || session == null)
                return Content(BuildReturnHtml(false, "Không tìm thấy phiên giao dịch hoặc đơn đã được thanh toán trước đó.", txnRef, 0), "text/html; charset=utf-8");

            long expectedVnpAmount = (long)Math.Round(session.ExpectedAmount * 100m, MidpointRounding.AwayFromZero);
            if (!long.TryParse(Request.Query["vnp_Amount"], out long vnpAmount) || vnpAmount != expectedVnpAmount)
            {
                _vnPay.RestorePendingSession(session);
                return Content(BuildReturnHtml(false, "Số tiền phản hồi từ VNPAY không khớp với hóa đơn.", txnRef, 0), "text/html; charset=utf-8");
            }

            string maGiaoDich = string.IsNullOrWhiteSpace(transactionNo) ? txnRef : transactionNo;
            var (_, result) = await _settlement.SettlePendingSessionAsync(session, "VNPAY", maGiaoDich);

            if (!result.Success || result.Data == null)
            {
                _vnPay.RestorePendingSession(session);
                return Content(BuildReturnHtml(false, result.Message, txnRef, 0), "text/html; charset=utf-8");
            }

            return Content(BuildReturnHtml(true, "Thanh toán VNPAY thành công! Hệ thống POS đã tự động cập nhật.", maGiaoDich, result.Data.TongThanhToan), "text/html; charset=utf-8");
        }

        // UC15: Tách hóa đơn theo danh sách (MaCTHD + SoLuongTach) và thanh toán ngay phần tách
        [HttpPost("split-bill")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> SplitBill([FromBody] SplitBillRequest req)
        {
            var (status, res) = await _settlement.ExecuteSplitBillCheckoutAsync(req);
            return StatusCode(status, res);
        }

        private static string BuildReturnHtml(bool success, string message, string txnRef, decimal amount)
        {
            string color = success ? "#228B5E" : "#D14343";
            string title = success ? "THANH TOÁN THÀNH CÔNG" : "THANH TOÁN KHÔNG THÀNH CÔNG";
            string amountHtml = amount > 0 ? $"<p><strong>Số tiền:</strong> {amount:N0} đ</p>" : "";

            return $@"<!DOCTYPE html>
<html lang='vi'>
<head><meta charset='utf-8'><title>{title}</title></head>
<body style='margin:0;padding:40px;background:#F9F6F1;font-family:Segoe UI,Arial,sans-serif;color:#2C211B;'>
  <div style='max-width:520px;margin:0 auto;background:#FFF;border-radius:14px;overflow:hidden;border:1px solid #E0D6CC;'>
    <div style='background:{color};color:#FFF;padding:20px 24px;'>
      <h2 style='margin:0;font-size:18px;'>{title}</h2>
      <div style='font-size:13px;opacity:0.9;margin-top:4px;'>The UIT Coffee • POS System</div>
    </div>
    <div style='padding:24px;font-size:14px;line-height:1.6;'>
      <p>{System.Net.WebUtility.HtmlEncode(message)}</p>
      <p><strong>Mã tham chiếu:</strong> {System.Net.WebUtility.HtmlEncode(txnRef)}</p>
      {amountHtml}
      <p style='color:#786A62;font-size:13px;margin-top:18px;'>Bạn có thể đóng tab trình duyệt này và quay lại màn hình thu ngân.</p>
    </div>
  </div>
</body>
</html>";
        }
    }
}
