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
        private readonly TableSessionRegistry _tableSessions;
        private readonly NotificationStoreService _notifications;

        public PaymentController(
            CafeDbContext db,
            VnPayService vnPay,
            SePayService sePay,
            PaymentSettlementService settlement,
            TableSessionRegistry tableSessions,
            NotificationStoreService notifications)
        {
            _db = db;
            _vnPay = vnPay;
            _sePay = sePay;
            _settlement = settlement;
            _tableSessions = tableSessions;
            _notifications = notifications;
        }

        // UC14: Lấy bảng tổng hợp hóa đơn hiện tại của bàn (gom đơn DangPhaChe & DaHoanThanh)
        [HttpGet("bill-by-table/{maBan}")]
        public async Task<IActionResult> GetBillByTable(int maBan)
        {
            if (!CallerClaimsHelper.IsStaff(User))
            {
                int? callerId = CallerClaimsHelper.GetUserId(User);
                if (callerId == null || !await _tableSessions.IsTableOwnedByCustomerAsync(_db, maBan, callerId.Value))
                    return StatusCode(403, ApiResponse<BillSummaryDto>.Fail("Bạn không có quyền xem hóa đơn của bàn này."));
            }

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

            return Ok(ApiResponse<BillSummaryDto>.Ok(BuildBillSummary(table, activeOrders)));
        }

        // Lấy bảng chi tiết hóa đơn theo một đơn hàng cụ thể (dùng cho Mang về hoặc thanh toán từng đơn)
        [HttpGet("bill-by-order/{maHD}")]
        public async Task<IActionResult> GetBillByOrder(int maHD)
        {
            var order = await _db.HoaDons
                .Include(h => h.Ban)
                .Include(h => h.KhachHang)
                .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                .FirstOrDefaultAsync(h => h.MaHD == maHD);

            if (order == null)
                return NotFound(ApiResponse<BillSummaryDto>.Fail($"Không tìm thấy đơn hàng #{maHD}."));

            if (!CallerClaimsHelper.IsStaff(User))
            {
                int? callerId = CallerClaimsHelper.GetUserId(User);
                bool ownsOrder = callerId.HasValue && (
                    order.MaKH == callerId.Value ||
                    (order.MaBan.HasValue && await _tableSessions.IsTableOwnedByCustomerAsync(_db, order.MaBan.Value, callerId.Value)));
                if (!ownsOrder)
                    return StatusCode(403, ApiResponse<BillSummaryDto>.Fail("Bạn không có quyền xem hóa đơn của đơn hàng này."));
            }

            if (order.TrangThaiDon == OrderStatus.DaThanhToan)
                return Conflict(ApiResponse<BillSummaryDto>.Fail($"Đơn hàng #{maHD} đã được thanh toán."));

            if (order.TrangThaiDon == OrderStatus.DaHuy)
                return Conflict(ApiResponse<BillSummaryDto>.Fail($"Đơn hàng #{maHD} đã bị hủy."));

            if (order.TrangThaiDon == OrderStatus.ChoXacNhan)
                return Conflict(ApiResponse<BillSummaryDto>.Fail($"Đơn #{maHD} đang Chờ xác nhận. Vui lòng duyệt đơn tại Quầy trước khi thanh toán!"));

            return Ok(ApiResponse<BillSummaryDto>.Ok(BuildBillSummary(order.Ban, new List<CafeServer.Models.HoaDon> { order }, order.MaHD)));
        }

        private static BillSummaryDto BuildBillSummary(CafeServer.Models.Ban? table, List<CafeServer.Models.HoaDon> activeOrders, int? targetOrderId = null)
        {
            var customer = activeOrders.Select(h => h.KhachHang).FirstOrDefault(k => k != null);
            var firstOrder = activeOrders[0];
            string loaiDon = firstOrder.LoaiDon;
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

            string tenBanDisplay = table?.TenBan
                ?? (loaiDon == OrderTypes.MangVe ? $"Mang về #{firstOrder.MaHD}" : $"Đơn #{firstOrder.MaHD}");

            return new BillSummaryDto
            {
                MaBan = table?.MaBan ?? firstOrder.MaBan,
                TargetOrderId = targetOrderId,
                LoaiDon = loaiDon,
                TenBan = tenBanDisplay,
                TrangThaiBan = table?.TrangThai ?? firstOrder.TrangThaiDon,
                MaKH = customer?.MaKH,
                TenKH = customer?.TenKH ?? "Khách lẻ",
                SDT = customer?.SDT,
                DiemTichLuy = customer?.DiemTichLuy ?? 0,
                HangThanhVien = customer?.HangThanhVien ?? "Khách lẻ",
                OrderIds = activeOrders.Select(o => o.MaHD).ToList(),
                Items = items,
                TamTinh = items.Sum(i => i.ThanhTien)
            };
        }

        // UC15: Kiểm tra mã khuyến mãi (Voucher) — hỗ trợ cả Thu ngân/Quản lý lẫn Khách hàng tự áp dụng
        [HttpPost("validate-voucher")]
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

        // UC14: Thanh toán tiền mặt (toàn bàn hoặc 1 đơn mang về/theo MaHD)
        [HttpPost("checkout-cash")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> CheckoutCash([FromBody] CheckoutRequest req)
        {
            int? callerStaffId = CallerClaimsHelper.GetUserId(User);
            if (!callerStaffId.HasValue)
                return Unauthorized(ApiResponse<CheckoutResultDto>.Fail("Phiên đăng nhập không hợp lệ."));

            if (req.MaHD.HasValue)
            {
                var (status, response) = await _settlement.ExecuteSingleOrderCheckoutAsync(
                    req.MaHD.Value,
                    callerStaffId,
                    req.MaKM,
                    req.DiemSuDung,
                    "TienMat",
                    null,
                    req.TienKhachDua);
                return StatusCode(status, response);
            }

            if (req.MaBan.HasValue)
            {
                var (status, response) = await _settlement.ExecuteFullTableCheckoutAsync(
                    req.MaBan.Value,
                    callerStaffId,
                    req.MaKM,
                    req.DiemSuDung,
                    "TienMat",
                    null,
                    req.TienKhachDua);
                return StatusCode(status, response);
            }

            return BadRequest(ApiResponse<CheckoutResultDto>.Fail("Vui lòng chọn bàn hoặc đơn hàng cần thanh toán."));
        }

        // UC08/UC14: Tạo mã VietQR động chuẩn NAPAS 247 (SePay tự động đối soát) hoặc VNPAY Sandbox
        [HttpPost("create-vnpay")]
        [HttpPost("create-vnpay-url")]
        [HttpPost("create-vietqr")]
        public async Task<IActionResult> CreateQrPayment([FromBody] VnPayCreateRequest req)
        {
            bool isStaff = CallerClaimsHelper.IsStaff(User);
            bool isManagerOrCashier = CallerClaimsHelper.IsManagerOrCashier(User);
            int? callerId = CallerClaimsHelper.GetUserId(User);

            int? effectiveMaNV = isManagerOrCashier ? callerId : null;
            string? effectiveMaKM = string.IsNullOrWhiteSpace(req.MaKM) ? null : req.MaKM.Trim();
            int effectiveDiemSuDung = Math.Max(0, req.DiemSuDung);

            List<CafeServer.Models.HoaDon> activeOrders;
            string targetLabel;
            int? sessionMaBan = req.MaBan;
            int? targetOrderId = req.MaHD;
            var effectiveSplitItems = isManagerOrCashier && !req.MaHD.HasValue ? req.SplitItems : null;

            if (req.MaHD.HasValue)
            {
                var order = await _db.HoaDons
                    .Include(h => h.Ban)
                    .Include(h => h.KhachHang)
                    .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                    .FirstOrDefaultAsync(h => h.MaHD == req.MaHD.Value);

                if (order == null)
                    return NotFound(ApiResponse<VnPayCreateResponse>.Fail($"Không tìm thấy đơn hàng #{req.MaHD.Value}."));

                if (!isStaff)
                {
                    bool ownsOrder = callerId.HasValue && (
                        order.MaKH == callerId.Value ||
                        (order.MaBan.HasValue && await _tableSessions.IsTableOwnedByCustomerAsync(_db, order.MaBan.Value, callerId.Value)));
                    if (!ownsOrder)
                        return StatusCode(403, ApiResponse<VnPayCreateResponse>.Fail("Bạn không có quyền tạo mã thanh toán cho đơn hàng này."));
                }

                if (order.TrangThaiDon == OrderStatus.DaThanhToan)
                    return Conflict(ApiResponse<VnPayCreateResponse>.Fail($"Đơn hàng #{order.MaHD} đã được thanh toán."));
                if (order.TrangThaiDon == OrderStatus.DaHuy)
                    return Conflict(ApiResponse<VnPayCreateResponse>.Fail($"Đơn hàng #{order.MaHD} đã bị hủy."));
                if (order.TrangThaiDon == OrderStatus.ChoXacNhan)
                    return Conflict(ApiResponse<VnPayCreateResponse>.Fail($"Đơn #{order.MaHD} còn đang Chờ xác nhận. Vui lòng duyệt đơn trước!"));

                sessionMaBan = order.MaBan;
                targetLabel = order.Ban?.TenBan ?? $"Đơn Mang về #{order.MaHD}";
                activeOrders = new List<CafeServer.Models.HoaDon> { order };
            }
            else if (req.MaBan.HasValue)
            {
                int maBan = req.MaBan.Value;
                if (!isStaff)
                {
                    if (callerId == null || !await _tableSessions.IsTableOwnedByCustomerAsync(_db, maBan, callerId.Value))
                        return StatusCode(403, ApiResponse<VnPayCreateResponse>.Fail("Bạn không có quyền tạo mã thanh toán cho bàn này."));
                }

                var table = await _db.Bans.FindAsync(maBan);
                if (table == null)
                    return NotFound(ApiResponse<VnPayCreateResponse>.Fail("Không tìm thấy bàn."));

                activeOrders = await _db.HoaDons
                    .Include(h => h.KhachHang)
                    .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                    .Where(h => h.MaBan == maBan
                                && h.TrangThaiDon != OrderStatus.DaThanhToan
                                && h.TrangThaiDon != OrderStatus.DaHuy)
                    .ToListAsync();

                if (activeOrders.Count == 0)
                    return BadRequest(ApiResponse<VnPayCreateResponse>.Fail("Bàn không có đơn hàng cần thanh toán."));

                if (activeOrders.Any(h => h.TrangThaiDon == OrderStatus.ChoXacNhan))
                    return Conflict(ApiResponse<VnPayCreateResponse>.Fail("Bàn còn đơn Chờ xác nhận. Vui lòng duyệt/hủy đơn chờ trước!"));

                targetLabel = table.TenBan;
            }
            else
            {
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail("Vui lòng chọn bàn hoặc đơn hàng để tạo mã QR."));
            }

            decimal tamTinh;
            if (effectiveSplitItems != null && effectiveSplitItems.Count > 0)
            {
                var (splitOk, splitErr, _, splitAmount) = PaymentSettlementService.ResolveSplitItems(targetLabel, activeOrders, effectiveSplitItems);
                if (!splitOk)
                    return BadRequest(ApiResponse<VnPayCreateResponse>.Fail(splitErr));
                tamTinh = splitAmount;
            }
            else
            {
                tamTinh = activeOrders.SelectMany(h => h.ChiTietHoaDons).Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
            }

            var customer = activeOrders.Select(h => h.KhachHang).FirstOrDefault(k => k != null);
            if (!isStaff && effectiveDiemSuDung > 0 && (customer == null || !callerId.HasValue || customer.MaKH != callerId.Value))
                return StatusCode(403, ApiResponse<VnPayCreateResponse>.Fail("Bạn chỉ có thể quy đổi điểm tích lũy của chính tài khoản mình."));

            var (calcOk, calcErr, _, _, _, _, tongThanhToan) =
                await _settlement.CalculateDiscountsAsync(tamTinh, effectiveMaKM, effectiveDiemSuDung, customer);

            if (!calcOk)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail(calcErr));

            if (tongThanhToan <= 0)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail("Số tiền thanh toán sau giảm giá bằng 0đ, vui lòng chọn thanh toán Tiền mặt."));

            var session = new VnPayPendingSession
            {
                MaBan = sessionMaBan,
                TargetOrderId = targetOrderId,
                MaNV = effectiveMaNV,
                MaKM = string.IsNullOrWhiteSpace(effectiveMaKM) ? null : effectiveMaKM.Trim().ToUpperInvariant(),
                DiemSuDung = effectiveDiemSuDung,
                ExpectedAmount = tongThanhToan,
                OrderIds = (effectiveSplitItems == null || effectiveSplitItems.Count == 0)
                    ? activeOrders.Select(o => o.MaHD).ToList()
                    : null,
                SplitItems = effectiveSplitItems,
                Provider = _sePay.IsEnabled ? "SePay" : "VnPay",
                CreatedByCustomerId = !isStaff ? callerId : customer?.MaKH,
                CreatedAt = DateTime.Now
            };

            if (_sePay.IsEnabled)
            {
                session.TxnRef = targetOrderId.HasValue
                    ? _sePay.GenerateTransferCodeForOrder(targetOrderId.Value)
                    : _sePay.GenerateTransferCode(sessionMaBan ?? 0);
                _vnPay.RegisterPendingSession(session);

                string qrImageUrl = _sePay.BuildSePayQrImageUrl(tongThanhToan, session.TxnRef);
                string emvQr = _sePay.BuildEmvCoVietQrPayload(tongThanhToan, session.TxnRef);

                Console.WriteLine($"[VIETQR] Đã tạo mã QR {_sePay.BankCode} ({_sePay.AccountNumber}) | {targetLabel} | {tongThanhToan:N0} đ | Nội dung: {session.TxnRef}");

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
            string orderInfo = targetOrderId.HasValue
                ? $"Thanh toan don {targetOrderId.Value} The UIT Coffee"
                : $"Thanh toan ban {sessionMaBan} The UIT Coffee";
            try
            {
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
            catch (InvalidOperationException ex)
            {
                return StatusCode(503, ApiResponse<VnPayCreateResponse>.Fail(ex.Message));
            }
        }

        // Client kiểm tra trạng thái thanh toán (bổ trợ cho SignalR để luôn tự động chuyển màn hình Thành công)
        [HttpGet("check-status/{txnRef}")]
        public async Task<IActionResult> CheckPaymentStatus(string txnRef)
        {
            if (string.IsNullOrWhiteSpace(txnRef))
                return BadRequest(ApiResponse<PaymentStatusCheckDto>.Fail("Mã giao dịch không hợp lệ."));

            string code = txnRef.Trim();
            bool isStaff = CallerClaimsHelper.IsStaff(User);
            int? callerId = CallerClaimsHelper.GetUserId(User);

            if ((_sePay.TryGetCompletedReceipt(code, out var doneReceipt) || _vnPay.TryGetCompletedReceipt(code, out doneReceipt)) && doneReceipt != null)
            {
                if (!isStaff)
                {
                    bool ownsReceipt = callerId.HasValue && (
                        (doneReceipt.MaBan.HasValue && await _tableSessions.IsTableOwnedByCustomerAsync(_db, doneReceipt.MaBan.Value, callerId.Value)) ||
                        await _db.HoaDons.AnyAsync(h => doneReceipt.PaidOrderIds.Contains(h.MaHD) && h.MaKH == callerId.Value));
                    if (!ownsReceipt)
                        return StatusCode(403, ApiResponse<PaymentStatusCheckDto>.Fail("Bạn không có quyền kiểm tra giao dịch này."));
                }

                return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
                {
                    TxnRef = code,
                    IsPaid = true,
                    StatusMessage = "Thanh toán chuyển khoản đã được xác nhận thành công!",
                    Receipt = doneReceipt
                }));
            }

            if (_vnPay.TryGetFailedSession(code, out var failedError, out var failedSnapshot) && failedSnapshot != null)
            {
                if (!isStaff && !await CanCustomerAccessPendingSessionAsync(failedSnapshot, callerId))
                    return StatusCode(403, ApiResponse<PaymentStatusCheckDto>.Fail("Bạn không có quyền kiểm tra giao dịch này."));

                return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
                {
                    TxnRef = code,
                    IsPaid = false,
                    IsFailed = true,
                    StatusMessage = failedError ?? "Phiên thanh toán không thể hoàn tất. Vui lòng tạo lại mã QR mới."
                }));
            }

            if (_vnPay.TryGetPendingSession(code, out var pending) && pending != null)
            {
                if (!isStaff && !await CanCustomerAccessPendingSessionAsync(pending, callerId))
                {
                    return StatusCode(403, ApiResponse<PaymentStatusCheckDto>.Fail("Bạn không có quyền kiểm tra giao dịch này."));
                }

                if (_sePay.IsEnabled && string.Equals(pending.Provider, "SePay", StringComparison.OrdinalIgnoreCase))
                {
                    var transactions = await _sePay.FetchRecentTransactionsAsync();
                    var matched = _sePay.FindMatchingTransaction(pending, transactions);
                    if (matched != null && _vnPay.TryTakePendingSession(code, out var lockedSession) && lockedSession != null)
                    {
                        string refNo = string.IsNullOrWhiteSpace(matched.ReferenceNumber) ? matched.Id : matched.ReferenceNumber;
                        var (statusCode, res) = await _settlement.SettlePendingSessionAsync(lockedSession, "VietQR", refNo);
                        if (res.Success && res.Data != null)
                        {
                            _sePay.MarkTransactionConsumed(matched.Id);
                            _vnPay.MarkSessionCompleted(code, res.Data);
                            return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
                            {
                                TxnRef = code,
                                IsPaid = true,
                                StatusMessage = res.Message,
                                Receipt = res.Data
                            }));
                        }

                        if (_vnPay.ShouldRetrySettlement(statusCode, lockedSession))
                        {
                            _vnPay.RestorePendingSession(lockedSession);
                        }
                        else
                        {
                            _vnPay.MarkSessionFailed(lockedSession, res.Message);
                            _sePay.MarkTransactionConsumed(matched.Id);
                            await _notifications.SaveAsync(
                                "QuanLy",
                                "Cảnh báo đối soát VietQR",
                                $"Nhận được chuyển khoản +{matched.AmountIn:N0} đ (Mã {lockedSession.TxnRef}, Ref {refNo}) nhưng chốt hóa đơn không thành công: {res.Message}",
                                "Urgent",
                                "tables");
                            return Ok(ApiResponse<PaymentStatusCheckDto>.Ok(new PaymentStatusCheckDto
                            {
                                TxnRef = code,
                                IsPaid = false,
                                IsFailed = true,
                                StatusMessage = res.Message
                            }));
                        }
                    }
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
            if (!_sePay.IsEnabled)
                return StatusCode(503, new { success = false, message = "SePay hiện đang tắt trên máy chủ." });

            if (!_sePay.ValidateWebhookApiKey(Request.Headers.Authorization.ToString()))
            {
                return Unauthorized(new { success = false, message = "SePay Webhook API Key không hợp lệ." });
            }

            try
            {
                string transferType = payload.TryGetProperty("transferType", out var tt) ? (tt.GetString() ?? "") : "in";
                if (!transferType.Equals("in", StringComparison.OrdinalIgnoreCase))
                    return Ok(new { success = true });

                string accountNumber = payload.TryGetProperty("accountNumber", out var accEl) ? (accEl.GetString() ?? "").Trim() : "";
                if (!_sePay.AccountNumberMatches(accountNumber))
                {
                    Console.WriteLine($"[SEPAY WEBHOOK] Bỏ qua giao dịch khác STK (nhận '{accountNumber}', mong đợi '{_sePay.AccountNumber}').");
                    return Ok(new { success = true });
                }

                decimal amount = payload.TryGetProperty("transferAmount", out var ta) && ta.TryGetDecimal(out var d) ? d : 0m;
                string content = payload.TryGetProperty("content", out var ct) ? (ct.GetString() ?? "") : "";
                string refNo = payload.TryGetProperty("referenceCode", out var rc) ? (rc.GetString() ?? "") : "";
                string txId = payload.TryGetProperty("id", out var idEl) ? idEl.ToString() : "";

                if (amount <= 0 || string.IsNullOrWhiteSpace(content))
                    return Ok(new { success = true });

                var tx = new SePayTransactionItem
                {
                    Id = txId,
                    AccountNumber = accountNumber,
                    AmountIn = amount,
                    TransactionContent = content,
                    ReferenceNumber = refNo,
                    TransactionDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                foreach (var session in _vnPay.GetAllPendingSessions().Where(s => string.Equals(s.Provider, "SePay", StringComparison.OrdinalIgnoreCase)))
                {
                    if (_sePay.FindMatchingTransaction(session, new List<SePayTransactionItem> { tx }) == null)
                        continue;

                    if (_vnPay.TryTakePendingSession(session.TxnRef, out var locked) && locked != null)
                    {
                        string finalRef = string.IsNullOrWhiteSpace(refNo) ? txId : refNo;
                        var (statusCode, settleRes) = await _settlement.SettlePendingSessionAsync(locked, "VietQR", finalRef);
                        if (settleRes.Success && settleRes.Data != null)
                        {
                            _sePay.MarkTransactionConsumed(txId);
                            _vnPay.MarkSessionCompleted(locked.TxnRef, settleRes.Data);
                        }
                        else if (_vnPay.ShouldRetrySettlement(statusCode, locked))
                        {
                            _vnPay.RestorePendingSession(locked);
                        }
                        else
                        {
                            _vnPay.MarkSessionFailed(locked, settleRes.Message);
                            _sePay.MarkTransactionConsumed(txId);
                            await _notifications.SaveAsync(
                                "QuanLy",
                                "Cảnh báo đối soát VietQR (Webhook)",
                                $"Nhận được chuyển khoản +{amount:N0} đ (Mã {locked.TxnRef}, Ref {finalRef}) nhưng chốt hóa đơn không thành công: {settleRes.Message}",
                                "Urgent",
                                "tables");
                        }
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

        [HttpPost("cancel-session/{txnRef}")]
        public async Task<IActionResult> CancelQrSession(string txnRef)
        {
            if (string.IsNullOrWhiteSpace(txnRef))
                return BadRequest(ApiResponse<bool>.Fail("Mã giao dịch không hợp lệ."));

            string code = txnRef.Trim();
            if (_vnPay.TryGetPendingSession(code, out var pending) && pending != null)
            {
                if (!CallerClaimsHelper.IsStaff(User)
                    && !await CanCustomerAccessPendingSessionAsync(pending, CallerClaimsHelper.GetUserId(User)))
                {
                    return StatusCode(403, ApiResponse<bool>.Fail("Bạn không có quyền hủy phiên thanh toán này."));
                }
                _vnPay.RemovePendingSession(code);
            }

            return Ok(ApiResponse<bool>.Ok(true));
        }

        private async Task<bool> CanCustomerAccessPendingSessionAsync(VnPayPendingSession pending, int? callerId)
        {
            if (!callerId.HasValue)
                return false;

            if (pending.CreatedByCustomerId.HasValue && pending.CreatedByCustomerId.Value == callerId.Value)
                return true;

            if (pending.MaBan.HasValue && await _tableSessions.IsTableOwnedByCustomerAsync(_db, pending.MaBan.Value, callerId.Value))
                return true;

            if (pending.TargetOrderId.HasValue)
                return await _db.HoaDons.AnyAsync(h => h.MaHD == pending.TargetOrderId.Value && h.MaKH == callerId.Value);

            return false;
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

            if (!string.Equals(session.Provider, "VnPay", StringComparison.OrdinalIgnoreCase))
            {
                _vnPay.RestorePendingSession(session);
                return Content(BuildReturnHtml(false, "Phiên giao dịch không thuộc cổng thanh toán VNPAY.", txnRef, 0), "text/html; charset=utf-8");
            }

            long expectedVnpAmount = (long)Math.Round(session.ExpectedAmount * 100m, MidpointRounding.AwayFromZero);
            if (!long.TryParse(Request.Query["vnp_Amount"], out long vnpAmount) || vnpAmount != expectedVnpAmount)
            {
                _vnPay.RestorePendingSession(session);
                return Content(BuildReturnHtml(false, "Số tiền phản hồi từ VNPAY không khớp với hóa đơn.", txnRef, 0), "text/html; charset=utf-8");
            }

            string maGiaoDich = string.IsNullOrWhiteSpace(transactionNo) ? txnRef : transactionNo;
            var (statusCode, result) = await _settlement.SettlePendingSessionAsync(session, "VNPAY", maGiaoDich);

            if (!result.Success || result.Data == null)
            {
                if (_vnPay.ShouldRetrySettlement(statusCode, session))
                    _vnPay.RestorePendingSession(session);
                else
                    _vnPay.MarkSessionFailed(session, result.Message);

                return Content(BuildReturnHtml(false, result.Message, txnRef, 0), "text/html; charset=utf-8");
            }

            _vnPay.MarkSessionCompleted(txnRef, result.Data);
            return Content(BuildReturnHtml(true, "Thanh toán VNPAY thành công! Hệ thống POS đã tự động cập nhật.", maGiaoDich, result.Data.TongThanhToan), "text/html; charset=utf-8");
        }

        // UC15: Tách hóa đơn theo danh sách (MaCTHD + SoLuongTach) và thanh toán ngay phần tách
        [HttpPost("split-bill")]
        [Authorize(Roles = "1,2")]
        public async Task<IActionResult> SplitBill([FromBody] SplitBillRequest req)
        {
            int? callerStaffId = CallerClaimsHelper.GetUserId(User);
            if (!callerStaffId.HasValue)
                return Unauthorized(ApiResponse<CheckoutResultDto>.Fail("Phiên đăng nhập không hợp lệ."));

            req.MaNV = callerStaffId.Value;
            var (status, res) = await _settlement.ExecuteSplitBillCheckoutAsync(req, verifiedStaffId: callerStaffId.Value);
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
