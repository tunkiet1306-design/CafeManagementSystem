using CafeServer.Data;
using CafeServer.Hubs;
using CafeServer.Models;
using CafeShared.Constants;
using CafeShared.DTOs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace CafeServer.Services
{
    public class PaymentSettlementService
    {
        private readonly CafeDbContext _db;
        private readonly IHubContext<CafeHub> _hub;
        private readonly SePayService _sePay;
        private readonly TableSessionRegistry _tableSessions;

        public PaymentSettlementService(
            CafeDbContext db,
            IHubContext<CafeHub> hub,
            SePayService sePay,
            TableSessionRegistry tableSessions)
        {
            _db = db;
            _hub = hub;
            _sePay = sePay;
            _tableSessions = tableSessions;
        }

        public async Task<(int StatusCode, ApiResponse<CheckoutResultDto> Response)> SettlePendingSessionAsync(
            VnPayPendingSession session,
            string phuongThucTT,
            string maGiaoDich)
        {
            var result = session.SplitItems != null && session.SplitItems.Count > 0
                ? await ExecuteSplitBillCheckoutAsync(new SplitBillRequest
                {
                    MaBan = session.MaBan,
                    MaNV = session.MaNV,
                    MaKM = session.MaKM,
                    DiemSuDung = session.DiemSuDung,
                    PhuongThucTT = phuongThucTT,
                    MaGiaoDich = maGiaoDich,
                    Items = session.SplitItems
                }, session.TxnRef, session.ExpectedAmount)
                : await ExecuteFullTableCheckoutAsync(
                    session.MaBan,
                    session.MaNV,
                    session.MaKM,
                    session.DiemSuDung,
                    phuongThucTT,
                    maGiaoDich,
                    session.ExpectedAmount,
                    session.TxnRef,
                    session.OrderIds,
                    session.ExpectedAmount);

            if (result.Response.Success && result.Response.Data != null)
            {
                _sePay.RememberCompletedReceipt(session.TxnRef, result.Response.Data);
            }

            return result;
        }

        public async Task<(int StatusCode, ApiResponse<CheckoutResultDto> Response)> ExecuteFullTableCheckoutAsync(
            int maBan,
            int? maNV,
            string? maKM,
            int diemSuDung,
            string phuongThucTT,
            string? maGiaoDich,
            decimal? tienKhachDuaInput,
            string? txnRef = null,
            List<int>? lockedOrderIds = null,
            decimal? expectedPaidAmount = null)
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                return await strategy.ExecuteAsync<(int StatusCode, ApiResponse<CheckoutResultDto> Response)>(async () =>
                {
                    _db.ChangeTracker.Clear();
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

                        var ordersToSettle = lockedOrderIds != null && lockedOrderIds.Count > 0
                            ? activeOrders.Where(h => lockedOrderIds.Contains(h.MaHD)).ToList()
                            : activeOrders;

                        if (lockedOrderIds != null && lockedOrderIds.Count > 0 && ordersToSettle.Count != lockedOrderIds.Count)
                        {
                            await tx.RollbackAsync();
                            return (409, ApiResponse<CheckoutResultDto>.Fail(
                                $"Đơn hàng trên {table.TenBan} đã thay đổi sau khi tạo mã QR. Vui lòng tạo lại mã thanh toán mới."));
                        }

                        if (ordersToSettle.Any(h => h.TrangThaiDon == OrderStatus.ChoXacNhan))
                        {
                            await tx.RollbackAsync();
                            return (409, ApiResponse<CheckoutResultDto>.Fail(
                                $"{table.TenBan} vẫn còn đơn Chờ xác nhận. Vui lòng duyệt hoặc hủy đơn chờ trước khi thanh toán."));
                        }

                        var allItems = ordersToSettle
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
                        var customer = ordersToSettle.Select(h => h.KhachHang).FirstOrDefault(k => k != null);
                        if (customer != null)
                        {
                            var lockedCustomer = await _db.KhachHangs
                                .FromSqlInterpolated($"SELECT * FROM KHACHHANG WITH (UPDLOCK, ROWLOCK) WHERE MaKH = {customer.MaKH}")
                                .FirstOrDefaultAsync();
                            if (lockedCustomer != null)
                            {
                                await _db.Entry(lockedCustomer).ReloadAsync();
                                customer = lockedCustomer;
                            }
                        }

                        var (calcOk, calcErr, km, giamVoucher, actualPointsUsed, giamDiem, tongThanhToan) =
                            await CalculateDiscountsAsync(tamTinh, maKM, diemSuDung, customer, lockVoucherRow: true);

                        if (!calcOk)
                        {
                            await tx.RollbackAsync();
                            return (400, ApiResponse<CheckoutResultDto>.Fail(calcErr));
                        }

                        if (expectedPaidAmount.HasValue && tongThanhToan != expectedPaidAmount.Value)
                        {
                            await tx.RollbackAsync();
                            return (409, ApiResponse<CheckoutResultDto>.Fail(
                                $"Số tiền hóa đơn ({tongThanhToan:N0} đ) không khớp với số tiền trên mã QR ({expectedPaidAmount.Value:N0} đ). Vui lòng tạo lại mã QR mới."));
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
                        DistributeDiscountAcrossOrders(ordersToSettle, tamTinh, totalDiscount);

                        foreach (var hd in ordersToSettle)
                        {
                            hd.MaKM = km?.MaKM;
                            hd.MaNV = maNV ?? hd.MaNV;
                            if (hd.TrangThaiDon == OrderStatus.DaHoanThanh)
                                hd.DaPhaCheXong = true;
                            hd.TrangThaiDon = OrderStatus.DaThanhToan;
                            hd.PhuongThucTT = phuongThucTT;
                            hd.MaGiaoDich = maGiaoDich;
                        }

                        bool tableReleased = ordersToSettle.Count == activeOrders.Count;
                        if (tableReleased)
                        {
                            var pendingSupports = await _db.YeuCauHoTros
                                .Where(y => y.MaBan == maBan && y.TrangThai == "ChoXuLy")
                                .ToListAsync();
                            foreach (var s in pendingSupports)
                                s.TrangThai = "DaXuLy";

                            table.TrangThai = TableStatus.Trong;
                        }
                        else if (table.TrangThai == TableStatus.ChoThanhToan)
                        {
                            table.TrangThai = TableStatus.DangPhucVu;
                        }

                        await _db.SaveChangesAsync();
                        await tx.CommitAsync();
                        if (tableReleased)
                            _tableSessions.RemoveTable(table.MaBan);

                        var thuNgan = maNV.HasValue
                            ? (await _db.NhanViens.FindAsync(maNV.Value))?.HoTen ?? "Thu ngân"
                            : "Tự động (SePay VietQR)";

                        var paidIds = ordersToSettle.Select(o => o.MaHD).ToList();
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
                            TableReleased = tableReleased,
                            Items = allItems
                        };

                        if (!string.IsNullOrWhiteSpace(txnRef))
                            _sePay.RememberCompletedReceipt(txnRef, receipt);

                        await BroadcastPaymentSignalsAsync(table, ordersToSettle, Array.Empty<HoaDon>(), tongThanhToan, phuongThucTT, maGiaoDich, txnRef, tableReleased, receipt);

                        return (200, ApiResponse<CheckoutResultDto>.Ok(receipt, $"Thanh toán thành công {table.TenBan} ({tongThanhToan:N0} đ)!"));
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                return (500, ApiResponse<CheckoutResultDto>.Fail($"Lỗi xử lý thanh toán: {ex.Message}"));
            }
        }

        public async Task<(int StatusCode, ApiResponse<CheckoutResultDto> Response)> ExecuteSplitBillCheckoutAsync(
            SplitBillRequest req,
            string? txnRef = null,
            decimal? expectedPaidAmount = null)
        {
            if (req.Items == null || req.Items.Count == 0)
                return (400, ApiResponse<CheckoutResultDto>.Fail("Vui lòng chọn ít nhất 1 món để tách thanh toán."));

            var strategy = _db.Database.CreateExecutionStrategy();
            try
            {
                return await strategy.ExecuteAsync<(int StatusCode, ApiResponse<CheckoutResultDto> Response)>(async () =>
                {
                    _db.ChangeTracker.Clear();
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
                        if (customer != null)
                        {
                            var lockedCustomer = await _db.KhachHangs
                                .FromSqlInterpolated($"SELECT * FROM KHACHHANG WITH (UPDLOCK, ROWLOCK) WHERE MaKH = {customer.MaKH}")
                                .FirstOrDefaultAsync();
                            if (lockedCustomer != null)
                            {
                                await _db.Entry(lockedCustomer).ReloadAsync();
                                customer = lockedCustomer;
                            }
                        }

                        var (calcOk, calcErr, km, giamVoucher, actualPointsUsed, giamDiem, tongThanhToan) =
                            await CalculateDiscountsAsync(splitTamTinh, req.MaKM, req.DiemSuDung, customer, lockVoucherRow: true);

                        if (!calcOk)
                        {
                            await tx.RollbackAsync();
                            return (400, ApiResponse<CheckoutResultDto>.Fail(calcErr));
                        }

                        if (expectedPaidAmount.HasValue && tongThanhToan != expectedPaidAmount.Value)
                        {
                            await tx.RollbackAsync();
                            return (409, ApiResponse<CheckoutResultDto>.Fail(
                                $"Số tiền tách hóa đơn ({tongThanhToan:N0} đ) không khớp với số tiền trên mã QR ({expectedPaidAmount.Value:N0} đ). Vui lòng tạo lại mã QR mới."));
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

                        var brewingSourceOrders = splitDetails
                            .Select(d => activeOrders.FirstOrDefault(o => o.MaHD == d.Source.MaHD))
                            .Where(o => o != null && o.TrangThaiDon != OrderStatus.DaHoanThanh && !o.DaPhaCheXong)
                            .Select(o => o!)
                            .ToList();

                        bool allSplitAlreadyBrewed = brewingSourceOrders.Count == 0;
                        var earliestBrewingOrder = brewingSourceOrders
                            .OrderBy(o => o.NgayLap)
                            .FirstOrDefault();

                        var splitOrder = new HoaDon
                        {
                            NgayLap = !allSplitAlreadyBrewed && earliestBrewingOrder != null
                                ? earliestBrewingOrder.NgayLap
                                : DateTime.Now,
                            TongTien = splitTamTinh,
                            MaNV = req.MaNV,
                            MaKH = customer?.MaKH,
                            MaBan = req.MaBan,
                            MaKM = km?.MaKM,
                            TienGiam = giamVoucher + giamDiem,
                            TrangThaiDon = OrderStatus.DaThanhToan,
                            DaPhaCheXong = allSplitAlreadyBrewed,
                            ThoiGianDuKienPhut = !allSplitAlreadyBrewed ? earliestBrewingOrder?.ThoiGianDuKienPhut : null,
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

                        int remainingOrdersCount = 0;
                        var removedOrders = new List<HoaDon>();
                        var modifiedOrders = new List<HoaDon>();
                        foreach (var oldOrder in activeOrders)
                        {
                            var remainingLines = oldOrder.ChiTietHoaDons.Where(c => c.SoLuong > 0).ToList();
                            if (remainingLines.Count == 0)
                            {
                                removedOrders.Add(oldOrder);
                                _db.HoaDons.Remove(oldOrder);
                            }
                            else
                            {
                                decimal newTotal = remainingLines.Sum(c => (c.DonGia + c.GiaTopping) * c.SoLuong);
                                if (newTotal != oldOrder.TongTien)
                                {
                                    oldOrder.TongTien = newTotal;
                                    modifiedOrders.Add(oldOrder);
                                }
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

                        if (tableReleased)
                            _tableSessions.RemoveTable(table.MaBan);

                        foreach (var bi in billItems)
                            bi.MaHD = splitOrder.MaHD;

                        var thuNgan = req.MaNV.HasValue
                            ? (await _db.NhanViens.FindAsync(req.MaNV.Value))?.HoTen ?? "Thu ngân"
                            : "Tự động (SePay VietQR)";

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

                        if (!string.IsNullOrWhiteSpace(txnRef))
                            _sePay.RememberCompletedReceipt(txnRef, receipt);

                        var notifyOrders = new List<HoaDon> { splitOrder };
                        notifyOrders.AddRange(removedOrders);

                        await BroadcastPaymentSignalsAsync(table, notifyOrders, modifiedOrders, tongThanhToan, phuongThucTT, req.MaGiaoDich, txnRef, tableReleased, receipt);

                        string msg = tableReleased
                            ? $"Đã thanh toán phần tách #{splitOrder.MaHD} ({tongThanhToan:N0} đ) và giải phóng {table.TenBan}."
                            : $"Đã tách và thanh toán đơn #{splitOrder.MaHD} ({tongThanhToan:N0} đ). {table.TenBan} vẫn còn món chưa thanh toán.";

                        return (200, ApiResponse<CheckoutResultDto>.Ok(receipt, msg));
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                return (500, ApiResponse<CheckoutResultDto>.Fail($"Lỗi tách hóa đơn: {ex.Message}"));
            }
        }

        public static (bool Ok, string Error, List<(ChiTietHoaDon Source, int Qty)> Details, decimal TamTinh) ResolveSplitItems(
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

            var lineMap = activeOrders.SelectMany(h => h.ChiTietHoaDons).ToDictionary(c => c.MaCTHD);
            var details = new List<(ChiTietHoaDon Source, int Qty)>();
            foreach (var itemReq in groupedReq)
            {
                if (!lineMap.TryGetValue(itemReq.MaCTHD, out var cthd))
                    return (false, $"Chi tiết món #{itemReq.MaCTHD} không thuộc đơn chưa thanh toán của {tableName}.", new(), 0);

                if (itemReq.SoLuongTach > cthd.SoLuong)
                    return (false, $"Số lượng tách của '{cthd.MonAn?.TenMon}' ({itemReq.SoLuongTach}) vượt quá số lượng hiện có ({cthd.SoLuong}).", new(), 0);

                details.Add((cthd, itemReq.SoLuongTach));
            }

            decimal tamTinh = details.Sum(x => (x.Source.DonGia + x.Source.GiaTopping) * x.Qty);
            return (true, string.Empty, details, tamTinh);
        }

        public async Task<(bool Ok, string Error, KhuyenMai? Km, decimal GiamVoucher)> ValidateVoucherInternalAsync(
            string maKM,
            decimal tamTinh,
            bool lockVoucherRow = false)
        {
            string code = maKM.Trim().ToUpperInvariant();
            var km = lockVoucherRow
                ? await _db.KhuyenMais
                    .FromSqlInterpolated($"SELECT * FROM KHUYENMAI WITH (UPDLOCK, ROWLOCK) WHERE MaKM = {code}")
                    .FirstOrDefaultAsync()
                : await _db.KhuyenMais.FirstOrDefaultAsync(x => x.MaKM == code);
            if (km == null)
                return (false, $"Mã khuyến mãi '{code}' không tồn tại.", null, 0);

            if (lockVoucherRow)
                await _db.Entry(km).ReloadAsync();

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

        public async Task<(bool Ok, string Error, KhuyenMai? Km, decimal GiamVoucher, int ActualPointsUsed, decimal GiamDiem, decimal TongThanhToan)>
            CalculateDiscountsAsync(decimal tamTinh, string? maKM, int diemSuDung, KhachHang? customer, bool lockVoucherRow = false)
        {
            if (diemSuDung < 0)
                return (false, "Số điểm sử dụng không hợp lệ.", null, 0, 0, 0, 0);

            KhuyenMai? km = null;
            decimal giamVoucher = 0;

            if (!string.IsNullOrWhiteSpace(maKM))
            {
                var (ok, err, foundKm, discount) = await ValidateVoucherInternalAsync(maKM, tamTinh, lockVoucherRow);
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
            List<HoaDon> settledOrders,
            IReadOnlyList<HoaDon> modifiedOrders,
            decimal tongThanhToan,
            string phuongThucTT,
            string? maGiaoDich,
            string? txnRef,
            bool tableReleased,
            CheckoutResultDto? receipt = null)
        {
            var paidOrderIds = settledOrders.Select(o => o.MaHD).ToList();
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

            foreach (var ord in settledOrders)
            {
                var orderEvt = new OrderStatusChangedEvent
                {
                    MaHD = ord.MaHD,
                    MaBan = table.MaBan,
                    TrangThaiDon = OrderStatus.DaThanhToan,
                    DaPhaCheXong = ord.DaPhaCheXong,
                    RequiresRefresh = !ord.DaPhaCheXong,
                    Message = $"Đơn #{ord.MaHD} đã thanh toán thành công."
                };
                await _hub.Clients.Group(SignalREvents.TableGroup(table.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, orderEvt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, orderEvt);
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, orderEvt);
            }

            foreach (var mod in modifiedOrders)
            {
                var modEvt = new OrderStatusChangedEvent
                {
                    MaHD = mod.MaHD,
                    MaBan = table.MaBan,
                    TrangThaiDon = mod.TrangThaiDon,
                    DaPhaCheXong = mod.DaPhaCheXong,
                    RequiresRefresh = true,
                    Message = $"Đơn #{mod.MaHD} đã tách bớt món đã thanh toán."
                };
                await _hub.Clients.Group(SignalREvents.TableGroup(table.MaBan)).SendAsync(SignalREvents.UpdateOrderStatus, modEvt);
                await _hub.Clients.Group(SignalREvents.GroupQuanLy).SendAsync(SignalREvents.UpdateOrderStatus, modEvt);
                await _hub.Clients.Group(SignalREvents.GroupKDS).SendAsync(SignalREvents.UpdateOrderStatus, modEvt);
            }
        }
    }
}
