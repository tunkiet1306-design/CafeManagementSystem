using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PaymentController : ControllerBase
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly VnPayService _vnPay;

        public PaymentController(CafeDbContext db, IHubContext<CafeHub> hub, VnPayService vnPay)
        {
            _db = db;
            _hub = hub;
            _vnPay = vnPay;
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
        public async Task<IActionResult> ValidateVoucher([FromBody] ApplyVoucherRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.MaKM))
                return BadRequest(ApiResponse<ApplyVoucherResponse>.Fail("Vui lòng nhập mã khuyến mãi."));

            if (req.TongTien <= 0)
                return BadRequest(ApiResponse<ApplyVoucherResponse>.Fail("Tổng đơn hàng không hợp lệ."));

            var (ok, msg, km, discountAmount) = await ValidateVoucherInternalAsync(req.MaKM, req.TongTien);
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
        public async Task<IActionResult> CheckoutCash([FromBody] CheckoutRequest req)
        {
            var (status, response) = await ExecuteFullTableCheckoutAsync(
                req.MaBan,
                req.MaNV,
                req.MaKM,
                req.DiemSuDung,
                "TienMat",
                null,
                req.TienKhachDua);

            return StatusCode(status, response);
        }

        // UC14: Tạo URL/QR thanh toán VNPAY Sandbox
        [HttpPost("create-vnpay")]
        [HttpPost("create-vnpay-url")]
        public async Task<IActionResult> CreateVnPayUrl([FromBody] VnPayCreateRequest req)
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
                var (splitOk, splitErr, _, splitAmount) = ResolveSplitItems(table.TenBan, activeOrders, req.SplitItems);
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
                await CalculateDiscountsAsync(tamTinh, req.MaKM, req.DiemSuDung, customer);

            if (!calcOk)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail(calcErr));

            if (tongThanhToan <= 0)
                return BadRequest(ApiResponse<VnPayCreateResponse>.Fail("Số tiền thanh toán sau giảm giá bằng 0đ, vui lòng chọn thanh toán Tiền mặt."));

            string clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
            string orderInfo = $"Thanh toan ban {req.MaBan} The UIT Coffee";

            var session = new VnPayPendingSession
            {
                MaBan = req.MaBan,
                MaNV = req.MaNV,
                MaKM = string.IsNullOrWhiteSpace(req.MaKM) ? null : req.MaKM.Trim().ToUpperInvariant(),
                DiemSuDung = req.DiemSuDung,
                ExpectedAmount = tongThanhToan,
                SplitItems = req.SplitItems
            };

            var (txnRef, paymentUrl) = _vnPay.CreatePaymentUrl(session, orderInfo, clientIp);

            return Ok(ApiResponse<VnPayCreateResponse>.Ok(new VnPayCreateResponse
            {
                TxnRef = txnRef,
                PaymentUrl = paymentUrl,
                QrContent = paymentUrl,
                SoTienThanhToan = tongThanhToan,
                OrderInfo = orderInfo
            }, "Đã tạo mã thanh toán VNPAY QR."));
        }

        // Callback từ VNPAY Sandbox (trả HTML hiển thị trên trình duyệt & bắn SignalR về WinForms)
        [HttpGet("vnpay-return")]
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
            (int status, ApiResponse<CheckoutResultDto> result) = session.SplitItems != null && session.SplitItems.Count > 0
                ? await ExecuteSplitBillCheckoutAsync(new SplitBillRequest
                {
                    MaBan = session.MaBan,
                    MaNV = session.MaNV,
                    MaKM = session.MaKM,
                    DiemSuDung = session.DiemSuDung,
                    PhuongThucTT = "VNPAY",
                    MaGiaoDich = maGiaoDich,
                    Items = session.SplitItems
                }, txnRef)
                : await ExecuteFullTableCheckoutAsync(
                    session.MaBan, session.MaNV, session.MaKM, session.DiemSuDung,
                    "VNPAY", maGiaoDich, session.ExpectedAmount, txnRef);

            if (!result.Success || result.Data == null)
            {
                _vnPay.RestorePendingSession(session);
                return Content(BuildReturnHtml(false, result.Message, txnRef, 0), "text/html; charset=utf-8");
            }

            return Content(BuildReturnHtml(true, "Thanh toán VNPAY thành công! Hệ thống POS đã tự động cập nhật.", maGiaoDich, result.Data.TongThanhToan), "text/html; charset=utf-8");
        }

        // Xác nhận thanh toán VNPAY Demo (dùng khi demo offline / chưa có Merchant Sandbox thật)
        [HttpPost("confirm-vnpay-demo")]
        public async Task<IActionResult> ConfirmVnPayDemo([FromBody] ConfirmVnPayDemoRequest req)
        {
            string maGiaoDich = string.IsNullOrWhiteSpace(req.TxnRef)
                ? $"VNPAY-DEMO-{DateTime.Now:yyyyMMddHHmmss}"
                : req.TxnRef.Trim();

            if (!string.IsNullOrWhiteSpace(req.TxnRef))
                _vnPay.TryTakePendingSession(req.TxnRef.Trim(), out _);

            if (req.SplitItems != null && req.SplitItems.Count > 0)
            {
                var (splitStatus, splitRes) = await ExecuteSplitBillCheckoutAsync(new SplitBillRequest
                {
                    MaBan = req.MaBan,
                    MaNV = req.MaNV,
                    MaKM = req.MaKM,
                    DiemSuDung = req.DiemSuDung,
                    PhuongThucTT = "VNPAY",
                    MaGiaoDich = maGiaoDich,
                    Items = req.SplitItems
                }, req.TxnRef);

                return StatusCode(splitStatus, splitRes);
            }

            var (status, res) = await ExecuteFullTableCheckoutAsync(
                req.MaBan, req.MaNV, req.MaKM, req.DiemSuDung,
                "VNPAY", maGiaoDich, null, req.TxnRef);

            return StatusCode(status, res);
        }

        // UC15: Tách hóa đơn theo danh sách (MaCTHD + SoLuongTach) và thanh toán ngay phần tách
        [HttpPost("split-bill")]
        public async Task<IActionResult> SplitBill([FromBody] SplitBillRequest req)
        {
            var (status, res) = await ExecuteSplitBillCheckoutAsync(req);
            return StatusCode(status, res);
        }

        // ==================== PRIVATE TRANSACTIONAL HELPERS ====================

        private async Task<(int StatusCode, ApiResponse<CheckoutResultDto> Response)> ExecuteFullTableCheckoutAsync(
            int maBan,
            int? maNV,
            string? maKM,
            int diemSuDung,
            string phuongThucTT,
            string? maGiaoDich,
            decimal? tienKhachDuaInput,
            string? txnRef = null)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var table = await _db.Bans
                    .FromSqlRaw("SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {0}", maBan)
                    .FirstOrDefaultAsync();

                if (table == null)
                {
                    await tx.RollbackAsync();
                    return (404, ApiResponse<CheckoutResultDto>.Fail("Không tìm thấy bàn."));
                }

                var activeOrders = await _db.HoaDons
                    .Include(h => h.KhachHang)
                    .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                    .Where(h => h.MaBan == maBan
                                && h.TrangThaiDon != OrderStatus.DaThanhToan
                                && h.TrangThaiDon != OrderStatus.DaHuy)
                    .OrderBy(h => h.NgayLap)
                    .ToListAsync();

                if (activeOrders.Count == 0)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail($"{table.TenBan} không có đơn hàng cần thanh toán."));
                }

                if (activeOrders.Any(h => h.TrangThaiDon == OrderStatus.ChoXacNhan))
                {
                    await tx.RollbackAsync();
                    return (409, ApiResponse<CheckoutResultDto>.Fail(
                        $"{table.TenBan} vẫn còn đơn Chờ xác nhận. Vui lòng duyệt hoặc hủy đơn chờ trước khi thanh toán."));
                }

                var allItems = activeOrders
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

                decimal tamTinh = allItems.Sum(i => i.ThanhTien);
                var customer = activeOrders.Select(h => h.KhachHang).FirstOrDefault(k => k != null);

                var (calcOk, calcErr, km, giamVoucher, actualPointsUsed, giamDiem, tongThanhToan) =
                    await CalculateDiscountsAsync(tamTinh, maKM, diemSuDung, customer);

                if (!calcOk)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail(calcErr));
                }

                decimal tienKhachDua = phuongThucTT == "TienMat"
                    ? (tienKhachDuaInput ?? tongThanhToan)
                    : tongThanhToan;

                if (phuongThucTT == "TienMat" && tienKhachDua < tongThanhToan)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail(
                        $"Tiền khách đưa ({tienKhachDua:N0} đ) nhỏ hơn số tiền cần thanh toán ({tongThanhToan:N0} đ)."));
                }

                decimal tienThoi = Math.Max(0m, tienKhachDua - tongThanhToan);

                if (km != null)
                    km.SoLuongConLai = Math.Max(0, km.SoLuongConLai - 1);

                int diemCongThem = 0;
                if (customer != null)
                {
                    customer.DiemTichLuy -= actualPointsUsed;
                    diemCongThem = (int)Math.Floor(tongThanhToan / 10000m);
                    customer.DiemTichLuy += diemCongThem;
                    customer.HangThanhVien = GetMembershipTier(customer.DiemTichLuy);
                }

                decimal totalDiscount = giamVoucher + giamDiem;
                DistributeDiscountAcrossOrders(activeOrders, tamTinh, totalDiscount);

                foreach (var hd in activeOrders)
                {
                    hd.MaKM = km?.MaKM;
                    hd.MaNV = maNV ?? hd.MaNV;
                    hd.TrangThaiDon = OrderStatus.DaThanhToan;
                    hd.PhuongThucTT = phuongThucTT;
                    hd.MaGiaoDich = maGiaoDich;
                }

                // Đánh dấu hoàn tất các yêu cầu hỗ trợ/thanh toán đang chờ của bàn
                var pendingSupports = await _db.YeuCauHoTros
                    .Where(y => y.MaBan == maBan && y.TrangThai == "ChoXuLy")
                    .ToListAsync();
                foreach (var s in pendingSupports)
                    s.TrangThai = "DaXuLy";

                table.TrangThai = TableStatus.Trong;

                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                var thuNgan = maNV.HasValue
                    ? (await _db.NhanViens.FindAsync(maNV.Value))?.HoTen ?? "Thu ngân"
                    : "Thu ngân";

                var paidIds = activeOrders.Select(o => o.MaHD).ToList();
                var receipt = new CheckoutResultDto
                {
                    PrimaryOrderId = paidIds[0],
                    PaidOrderIds = paidIds,
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    NgayThanhToan = DateTime.Now,
                    ThuNgan = thuNgan,
                    KhachHang = customer?.TenKH ?? "Khách lẻ",
                    TamTinh = tamTinh,
                    MaKM = km?.MaKM,
                    GiamVoucher = giamVoucher,
                    DiemDaDung = actualPointsUsed,
                    GiamDiem = giamDiem,
                    TongThanhToan = tongThanhToan,
                    TienKhachDua = tienKhachDua,
                    TienThoi = tienThoi,
                    PhuongThucTT = phuongThucTT,
                    MaGiaoDich = maGiaoDich,
                    DiemCongThem = diemCongThem,
                    TongDiemMoi = customer?.DiemTichLuy ?? 0,
                    HangThanhVienMoi = customer?.HangThanhVien,
                    TableReleased = true,
                    Items = allItems
                };

                await BroadcastPaymentSignalsAsync(table, paidIds, tongThanhToan, phuongThucTT, maGiaoDich, txnRef, tableReleased: true, receipt: receipt);

                return (200, ApiResponse<CheckoutResultDto>.Ok(receipt, $"Thanh toán thành công {table.TenBan} ({tongThanhToan:N0} đ)!"));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return (500, ApiResponse<CheckoutResultDto>.Fail($"Lỗi xử lý thanh toán: {ex.Message}"));
            }
        }

        private async Task<(int StatusCode, ApiResponse<CheckoutResultDto> Response)> ExecuteSplitBillCheckoutAsync(
            SplitBillRequest req,
            string? txnRef = null)
        {
            if (req.Items == null || req.Items.Count == 0)
                return (400, ApiResponse<CheckoutResultDto>.Fail("Vui lòng chọn ít nhất 1 món để tách thanh toán."));

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            try
            {
                var table = await _db.Bans
                    .FromSqlRaw("SELECT * FROM BAN WITH (UPDLOCK, ROWLOCK) WHERE MaBan = {0}", req.MaBan)
                    .FirstOrDefaultAsync();

                if (table == null)
                {
                    await tx.RollbackAsync();
                    return (404, ApiResponse<CheckoutResultDto>.Fail("Không tìm thấy bàn."));
                }

                var activeOrders = await _db.HoaDons
                    .Include(h => h.KhachHang)
                    .Include(h => h.ChiTietHoaDons).ThenInclude(c => c.MonAn)
                    .Where(h => h.MaBan == req.MaBan
                                && h.TrangThaiDon != OrderStatus.DaThanhToan
                                && h.TrangThaiDon != OrderStatus.DaHuy)
                    .OrderBy(h => h.NgayLap)
                    .ToListAsync();

                if (activeOrders.Count == 0)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail($"{table.TenBan} không còn đơn hàng chưa thanh toán."));
                }

                if (activeOrders.Any(h => h.TrangThaiDon == OrderStatus.ChoXacNhan))
                {
                    await tx.RollbackAsync();
                    return (409, ApiResponse<CheckoutResultDto>.Fail(
                        $"{table.TenBan} vẫn còn đơn Chờ xác nhận. Vui lòng duyệt hoặc hủy đơn chờ trước khi tách thanh toán."));
                }

                var (splitOk, splitErr, splitDetails, splitTamTinh) = ResolveSplitItems(table.TenBan, activeOrders, req.Items);
                if (!splitOk)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail(splitErr));
                }

                var customer = activeOrders.Select(h => h.KhachHang).FirstOrDefault(k => k != null);

                var (calcOk, calcErr, km, giamVoucher, actualPointsUsed, giamDiem, tongThanhToan) =
                    await CalculateDiscountsAsync(splitTamTinh, req.MaKM, req.DiemSuDung, customer);

                if (!calcOk)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail(calcErr));
                }

                string phuongThucTT = string.IsNullOrWhiteSpace(req.PhuongThucTT) ? "TienMat" : req.PhuongThucTT.Trim();
                decimal tienKhachDua = phuongThucTT == "TienMat"
                    ? (req.TienKhachDua ?? tongThanhToan)
                    : tongThanhToan;

                if (phuongThucTT == "TienMat" && tienKhachDua < tongThanhToan)
                {
                    await tx.RollbackAsync();
                    return (400, ApiResponse<CheckoutResultDto>.Fail(
                        $"Tiền khách đưa ({tienKhachDua:N0} đ) nhỏ hơn số tiền cần thanh toán ({tongThanhToan:N0} đ)."));
                }

                decimal tienThoi = Math.Max(0m, tienKhachDua - tongThanhToan);

                if (km != null)
                    km.SoLuongConLai = Math.Max(0, km.SoLuongConLai - 1);

                int diemCongThem = 0;
                if (customer != null)
                {
                    customer.DiemTichLuy -= actualPointsUsed;
                    diemCongThem = (int)Math.Floor(tongThanhToan / 10000m);
                    customer.DiemTichLuy += diemCongThem;
                    customer.HangThanhVien = GetMembershipTier(customer.DiemTichLuy);
                }

                // Tạo hóa đơn mới cho phần tách đã thanh toán
                var splitOrder = new HoaDon
                {
                    NgayLap = DateTime.Now,
                    TongTien = splitTamTinh,
                    MaNV = req.MaNV,
                    MaKH = customer?.MaKH,
                    MaBan = req.MaBan,
                    MaKM = km?.MaKM,
                    TienGiam = giamVoucher + giamDiem,
                    TrangThaiDon = OrderStatus.DaThanhToan,
                    PhuongThucTT = phuongThucTT,
                    MaGiaoDich = req.MaGiaoDich
                };

                var billItems = new List<BillLineItemDto>();
                foreach (var (src, qty) in splitDetails)
                {
                    splitOrder.ChiTietHoaDons.Add(new ChiTietHoaDon
                    {
                        MaMon = src.MaMon,
                        SoLuong = qty,
                        DonGia = src.DonGia,
                        GiaTopping = src.GiaTopping,
                        GhiChu = src.GhiChu
                    });

                    billItems.Add(new BillLineItemDto
                    {
                        MaCTHD = src.MaCTHD,
                        MaHD = src.MaHD,
                        MaMon = src.MaMon,
                        TenMon = src.MonAn?.TenMon ?? $"Món #{src.MaMon}",
                        SoLuong = qty,
                        DonGia = src.DonGia,
                        GiaTopping = src.GiaTopping,
                        GhiChu = src.GhiChu
                    });

                    src.SoLuong -= qty;
                    if (src.SoLuong <= 0)
                        _db.ChiTietHoaDons.Remove(src);
                }

                _db.HoaDons.Add(splitOrder);

                // Cập nhật lại tổng tiền hoặc xóa hóa đơn gốc nếu không còn món nào
                int remainingOrdersCount = 0;
                var removedOrderIds = new List<int>();
                foreach (var oldOrder in activeOrders)
                {
                    var remainingLines = oldOrder.ChiTietHoaDons.Where(c => c.SoLuong > 0).ToList();
                    if (remainingLines.Count == 0)
                    {
                        removedOrderIds.Add(oldOrder.MaHD);
                        _db.HoaDons.Remove(oldOrder);
                    }
                    else
                    {
                        oldOrder.TongTien = remainingLines.Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
                        remainingOrdersCount++;
                    }
                }

                bool tableReleased = remainingOrdersCount == 0;
                if (tableReleased)
                {
                    table.TrangThai = TableStatus.Trong;
                    var pendingSupports = await _db.YeuCauHoTros
                        .Where(y => y.MaBan == req.MaBan && y.TrangThai == "ChoXuLy")
                        .ToListAsync();
                    foreach (var s in pendingSupports)
                        s.TrangThai = "DaXuLy";
                }

                await _db.SaveChangesAsync();
                await tx.CommitAsync();

                foreach (var bi in billItems)
                    bi.MaHD = splitOrder.MaHD;

                var thuNgan = req.MaNV.HasValue
                    ? (await _db.NhanViens.FindAsync(req.MaNV.Value))?.HoTen ?? "Thu ngân"
                    : "Thu ngân";

                var receipt = new CheckoutResultDto
                {
                    PrimaryOrderId = splitOrder.MaHD,
                    PaidOrderIds = new List<int> { splitOrder.MaHD },
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    NgayThanhToan = DateTime.Now,
                    ThuNgan = thuNgan,
                    KhachHang = customer?.TenKH ?? "Khách lẻ",
                    TamTinh = splitTamTinh,
                    MaKM = km?.MaKM,
                    GiamVoucher = giamVoucher,
                    DiemDaDung = actualPointsUsed,
                    GiamDiem = giamDiem,
                    TongThanhToan = tongThanhToan,
                    TienKhachDua = tienKhachDua,
                    TienThoi = tienThoi,
                    PhuongThucTT = phuongThucTT,
                    MaGiaoDich = req.MaGiaoDich,
                    DiemCongThem = diemCongThem,
                    TongDiemMoi = customer?.DiemTichLuy ?? 0,
                    HangThanhVienMoi = customer?.HangThanhVien,
                    TableReleased = tableReleased,
                    Items = billItems
                };

                var notifyOrderIds = new List<int> { splitOrder.MaHD };
                notifyOrderIds.AddRange(removedOrderIds);

                await BroadcastPaymentSignalsAsync(
                    table,
                    notifyOrderIds,
                    tongThanhToan,
                    phuongThucTT,
                    req.MaGiaoDich,
                    txnRef,
                    tableReleased,
                    receipt);

                string msg = tableReleased
                    ? $"Đã thanh toán phần tách #{splitOrder.MaHD} ({tongThanhToan:N0} đ) và giải phóng {table.TenBan}."
                    : $"Đã tách và thanh toán đơn #{splitOrder.MaHD} ({tongThanhToan:N0} đ). {table.TenBan} vẫn còn món chưa thanh toán.";

                return (200, ApiResponse<CheckoutResultDto>.Ok(receipt, msg));
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return (500, ApiResponse<CheckoutResultDto>.Fail($"Lỗi tách hóa đơn: {ex.Message}"));
            }
        }

        private static (bool Ok, string Error, List<(ChiTietHoaDon Source, int Qty)> Details, decimal TamTinh) ResolveSplitItems(
            string tableName,
            List<HoaDon> activeOrders,
            List<SplitBillItemRequest> requestedItems)
        {
            var groupedReq = requestedItems
                .GroupBy(i => i.MaCTHD)
                .Select(g => new { MaCTHD = g.Key, SoLuongTach = g.Sum(x => x.SoLuongTach) })
                .ToList();

            if (groupedReq.Count == 0 || groupedReq.Any(x => x.SoLuongTach <= 0))
                return (false, "Số lượng tách phải lớn hơn 0.", new(), 0);

            var lineMap = activeOrders
                .SelectMany(h => h.ChiTietHoaDons)
                .ToDictionary(c => c.MaCTHD);

            var details = new List<(ChiTietHoaDon Source, int Qty)>();
            foreach (var itemReq in groupedReq)
            {
                if (!lineMap.TryGetValue(itemReq.MaCTHD, out var cthd))
                    return (false, $"Chi tiết món #{itemReq.MaCTHD} không thuộc đơn chưa thanh toán của {tableName}.", new(), 0);

                if (itemReq.SoLuongTach > cthd.SoLuong)
                {
                    return (false,
                        $"Số lượng tách của '{cthd.MonAn?.TenMon}' ({itemReq.SoLuongTach}) vượt quá số lượng hiện có ({cthd.SoLuong}).",
                        new(), 0);
                }

                details.Add((cthd, itemReq.SoLuongTach));
            }

            decimal tamTinh = details.Sum(x => (x.Source.DonGia + x.Source.GiaTopping) * x.Qty);
            return (true, string.Empty, details, tamTinh);
        }

        private async Task<(bool Ok, string Error, KhuyenMai? Km, decimal GiamVoucher)> ValidateVoucherInternalAsync(string maKM, decimal tamTinh)
        {
            string code = maKM.Trim().ToUpperInvariant();
            var km = await _db.KhuyenMais.FirstOrDefaultAsync(x => x.MaKM == code);
            if (km == null)
                return (false, $"Mã khuyến mãi '{code}' không tồn tại.", null, 0);

            DateTime now = DateTime.Now;
            if (now < km.NgayBatDau || now > km.NgayKetThuc)
                return (false, $"Mã '{km.MaKM}' chưa đến hạn hoặc đã hết hạn áp dụng.", null, 0);

            if (km.SoLuongConLai <= 0)
                return (false, $"Mã '{km.MaKM}' đã hết lượt sử dụng.", null, 0);

            if (tamTinh < km.DonToiThieu)
                return (false, $"Mã '{km.MaKM}' chỉ áp dụng cho đơn từ {km.DonToiThieu:N0} đ trở lên.", null, 0);

            decimal discount = Math.Round(tamTinh * km.PhanTramGiam / 100m, 0, MidpointRounding.AwayFromZero);
            return (true, string.Empty, km, discount);
        }

        private async Task<(bool Ok, string Error, KhuyenMai? Km, decimal GiamVoucher, int ActualPointsUsed, decimal GiamDiem, decimal TongThanhToan)>
            CalculateDiscountsAsync(decimal tamTinh, string? maKM, int diemSuDung, KhachHang? customer)
        {
            if (diemSuDung < 0)
                return (false, "Số điểm sử dụng không hợp lệ.", null, 0, 0, 0, 0);

            KhuyenMai? km = null;
            decimal giamVoucher = 0;

            if (!string.IsNullOrWhiteSpace(maKM))
            {
                var (ok, err, foundKm, discount) = await ValidateVoucherInternalAsync(maKM, tamTinh);
                if (!ok)
                    return (false, err, null, 0, 0, 0, 0);

                km = foundKm;
                giamVoucher = discount;
            }

            decimal afterVoucher = Math.Max(0m, tamTinh - giamVoucher);
            int actualPointsUsed = 0;
            decimal giamDiem = 0;

            if (diemSuDung > 0)
            {
                if (customer == null)
                    return (false, "Đơn hàng của khách lẻ không có điểm tích lũy để quy đổi.", null, 0, 0, 0, 0);

                if (diemSuDung > customer.DiemTichLuy)
                    return (false, $"Khách chỉ có {customer.DiemTichLuy} điểm tích lũy, không đủ để dùng {diemSuDung} điểm.", null, 0, 0, 0, 0);

                int maxUsablePoints = (int)Math.Floor(afterVoucher / 1000m);
                actualPointsUsed = Math.Min(diemSuDung, maxUsablePoints);
                giamDiem = actualPointsUsed * 1000m;
            }

            decimal tongThanhToan = Math.Max(0m, afterVoucher - giamDiem);
            return (true, string.Empty, km, giamVoucher, actualPointsUsed, giamDiem, tongThanhToan);
        }

        private static void DistributeDiscountAcrossOrders(List<HoaDon> orders, decimal totalTamTinh, decimal totalDiscount)
        {
            if (orders.Count == 0 || totalDiscount <= 0 || totalTamTinh <= 0)
            {
                foreach (var o in orders) o.TienGiam = 0;
                return;
            }

            decimal remaining = totalDiscount;
            for (int i = 0; i < orders.Count; i++)
            {
                if (i == orders.Count - 1)
                {
                    orders[i].TienGiam = Math.Min(orders[i].TongTien, remaining);
                }
                else
                {
                    decimal share = Math.Round(totalDiscount * (orders[i].TongTien / totalTamTinh), 0, MidpointRounding.AwayFromZero);
                    share = Math.Min(share, Math.Min(orders[i].TongTien, remaining));
                    orders[i].TienGiam = share;
                    remaining -= share;
                }
            }
        }

        private static string GetMembershipTier(int points) => points switch
        {
            >= 600 => "Kim Cương",
            >= 300 => "Vàng",
            >= 100 => "Bạc",
            _ => "Thành viên"
        };

        private async Task BroadcastPaymentSignalsAsync(
            Ban table,
            List<int> paidOrderIds,
            decimal tongThanhToan,
            string phuongThucTT,
            string? maGiaoDich,
            string? txnRef,
            bool tableReleased,
            CheckoutResultDto? receipt = null)
        {
            if (tableReleased)
            {
                await _hub.Clients.All.SendAsync(SignalREvents.UpdateTableStatus, new TableStatusChangedEvent
                {
                    MaBan = table.MaBan,
                    TenBan = table.TenBan,
                    TrangThai = table.TrangThai
                });
            }

            var payEvt = new PaymentSuccessEvent
            {
                MaBan = table.MaBan,
                TenBan = table.TenBan,
                PaidOrderIds = paidOrderIds,
                TongThanhToan = tongThanhToan,
                PhuongThucTT = phuongThucTT,
                MaGiaoDich = maGiaoDich,
                TxnRef = txnRef,
                TableReleased = tableReleased,
                Message = $"{table.TenBan} đã thanh toán {tongThanhToan:N0} đ ({phuongThucTT}).",
                Receipt = receipt
            };

            await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.NotifyPaymentSuccess, payEvt);
            await _hub.Clients.Group(SignalREvents.TableGroup(table.MaBan)).SendAsync(SignalREvents.NotifyPaymentSuccess, payEvt);

            foreach (int maHD in paidOrderIds)
            {
                var orderEvt = new OrderStatusChangedEvent
                {
                    MaHD = maHD,
                    MaBan = table.MaBan,
                    TrangThaiDon = OrderStatus.DaThanhToan,
                    Message = $"Đơn #{maHD} đã thanh toán thành công."
                };
                await _hub.Clients.Group(SignalREvents.TableGroup(table.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, orderEvt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, orderEvt);
            }
        }

        private static string BuildReturnHtml(bool success, string message, string txnRef, decimal amount)
        {
            string color = success ? "#228B5E" : "#D14343";
            string title = success ? "THANH TOÁN VNPAY THÀNH CÔNG" : "THANH TOÁN VNPAY KHÔNG THÀNH CÔNG";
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
