using CafeShared.Constants;

namespace CafeShared.DTOs
{
    // ===================== PHẦN 1: KDS (PHA CHẾ) =====================

    public class KdsOrderCardDto
    {
        public int MaHD { get; set; }
        public DateTime NgayLap { get; set; }
        public int? MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public string? TenKH { get; set; }
        public string TrangThaiDon { get; set; } = string.Empty;
        public int ThoiGianDuKienPhut { get; set; }
        public DateTime? ThoiGianDuKienXong { get; set; }
        public bool DaThanhToan { get; set; }
        public bool DaPhaCheXong { get; set; }
        public List<OrderItemDto> Items { get; set; } = new();
    }

    public class UpdateOrderEtaRequest
    {
        public int ThoiGianDuKienPhut { get; set; }
    }

    public class ReportOutOfStockRequest
    {
        public int MaMon { get; set; }
        public int? MaNV { get; set; }
        public string? LyDo { get; set; }
    }

    public class ItemOutOfStockEvent
    {
        public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        public int? MaBan { get; set; }
        public int? MaKH { get; set; }
        public string? TenBan { get; set; }
        public List<int> AffectedOrderIds { get; set; } = new();
        public List<int> AutoCancelledOrderIds { get; set; } = new();
        public List<int> AdjustedOrderIds { get; set; } = new();
        public List<int> PaidAffectedOrderIds { get; set; } = new();
        public string Message { get; set; } = string.Empty;
        public DateTime ThoiGianBao { get; set; } = DateTime.Now;
    }

    // ===================== PHẦN 2: THANH TOÁN / VOUCHER / VNPAY =====================

    public class BillLineItemDto
    {
        public int MaCTHD { get; set; }
        public int MaHD { get; set; }
        public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        public int SoLuong { get; set; }
        public decimal DonGia { get; set; }
        public decimal GiaTopping { get; set; }
        public decimal ThanhTien => (DonGia + GiaTopping) * SoLuong;
        public string? GhiChu { get; set; }
    }

    public class BillSummaryDto
    {
        public int? MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public int? TargetOrderId { get; set; }
        public string TrangThaiBan { get; set; } = string.Empty;
        public int? MaKH { get; set; }
        public string? TenKH { get; set; }
        public string? SDT { get; set; }
        public int DiemTichLuy { get; set; }
        public string? HangThanhVien { get; set; }
        public List<int> OrderIds { get; set; } = new();
        public List<BillLineItemDto> Items { get; set; } = new();
        public decimal TamTinh { get; set; }
    }

    public class ApplyVoucherRequest
    {
        public string MaKM { get; set; } = string.Empty;
        public decimal TongTien { get; set; }
    }

    public class ApplyVoucherResponse
    {
        public string MaKM { get; set; } = string.Empty;
        public string TenKM { get; set; } = string.Empty;
        public int PhanTramGiam { get; set; }
        public decimal DonToiThieu { get; set; }
        public decimal SoTienGiam { get; set; }
        public decimal TongSauGiam { get; set; }
    }

    public class CheckoutRequest
    {
        public int? MaBan { get; set; }
        public int? MaHD { get; set; }
        public int? MaNV { get; set; }
        public string? MaKM { get; set; }
        public int DiemSuDung { get; set; }
        public decimal? TienKhachDua { get; set; }
    }

    public class SplitBillItemRequest
    {
        public int MaCTHD { get; set; }
        public int SoLuongTach { get; set; }
    }

    public class SplitBillRequest
    {
        public int MaBan { get; set; }
        public int? MaNV { get; set; }
        public string? MaKM { get; set; }
        public int DiemSuDung { get; set; }
        public string PhuongThucTT { get; set; } = "TienMat";
        public decimal? TienKhachDua { get; set; }
        public string? MaGiaoDich { get; set; }
        public List<SplitBillItemRequest> Items { get; set; } = new();
    }

    public class VnPayCreateRequest
    {
        public int? MaBan { get; set; }
        public int? MaHD { get; set; }
        public int? MaNV { get; set; }
        public string? MaKM { get; set; }
        public int DiemSuDung { get; set; }
        public List<SplitBillItemRequest>? SplitItems { get; set; }
    }

    public class VnPayCreateResponse
    {
        public string TxnRef { get; set; } = string.Empty;
        public string PaymentUrl { get; set; } = string.Empty;
        public string QrContent { get; set; } = string.Empty;
        public string? QrImageUrl { get; set; }
        public string BankName { get; set; } = string.Empty;
        public string AccountNumber { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public decimal SoTienThanhToan { get; set; }
        public string OrderInfo { get; set; } = string.Empty;
        public bool AutoCheckEnabled { get; set; }
    }

    public class PaymentStatusCheckDto
    {
        public string TxnRef { get; set; } = string.Empty;
        public bool IsPaid { get; set; }
        public bool IsFailed { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public CheckoutResultDto? Receipt { get; set; }
    }

    public class ConfirmVnPayDemoRequest
    {
        public int MaBan { get; set; }
        public int? MaNV { get; set; }
        public string? MaKM { get; set; }
        public int DiemSuDung { get; set; }
        public string? TxnRef { get; set; }
        public List<SplitBillItemRequest>? SplitItems { get; set; }
    }

    public class CheckoutResultDto
    {
        public int PrimaryOrderId { get; set; }
        public List<int> PaidOrderIds { get; set; } = new();
        public int? MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public DateTime NgayThanhToan { get; set; }
        public string ThuNgan { get; set; } = string.Empty;
        public string KhachHang { get; set; } = "Khách lẻ";
        public decimal TamTinh { get; set; }
        public string? MaKM { get; set; }
        public decimal GiamVoucher { get; set; }
        public int DiemDaDung { get; set; }
        public decimal GiamDiem { get; set; }
        public decimal TongThanhToan { get; set; }
        public decimal TienKhachDua { get; set; }
        public decimal TienThoi { get; set; }
        public string PhuongThucTT { get; set; } = string.Empty;
        public string? BankName { get; set; }
        public string? MaGiaoDich { get; set; }
        public int DiemCongThem { get; set; }
        public int TongDiemMoi { get; set; }
        public string? HangThanhVienMoi { get; set; }
        public bool TableReleased { get; set; }
        public List<BillLineItemDto> Items { get; set; } = new();
    }

    public class PaymentSuccessEvent
    {
        public int? MaBan { get; set; }
        public int? MaKH { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public List<int> PaidOrderIds { get; set; } = new();
        public decimal TongThanhToan { get; set; }
        public string PhuongThucTT { get; set; } = string.Empty;
        public string? BankName { get; set; }
        public string? MaGiaoDich { get; set; }
        public string? TxnRef { get; set; }
        public bool TableReleased { get; set; }
        public string Message { get; set; } = string.Empty;
        public CheckoutResultDto? Receipt { get; set; }
    }
}
