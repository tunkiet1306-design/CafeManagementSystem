namespace CafeShared.DTOs
{
    // ==================== QUẢN LÝ SƠ ĐỒ BÀN & ĐIỀU PHỐI (UC12) ====================

    public class TableOverviewDto
    {
        public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string TrangThai { get; set; } = string.Empty;
        public int ActiveOrderCount { get; set; }
        public int PendingApprovalCount { get; set; }
        public int PendingSupportCount { get; set; }
        public decimal CurrentTotal { get; set; }
        public string? CustomerName { get; set; }
        public List<int> ActiveOrderIds { get; set; } = new();
    }

    public class TransferTableRequest
    {
        public int FromMaBan { get; set; }
        public int ToMaBan { get; set; }
    }

    public class MergeTableRequest
    {
        public int FromMaBan { get; set; }
        public int ToMaBan { get; set; }
    }

    public class SplitTableRequest
    {
        public int FromMaBan { get; set; }
        public int ToMaBan { get; set; }
        public List<SplitBillItemRequest> Items { get; set; } = new();
    }

    // ==================== XỬ LÝ ĐƠN HÀNG & TRỪ / HOÀN KHO (UC09) ====================

    public class ApproveOrderRequest
    {
        public int? MaNV { get; set; }
    }

    public class RejectOrderRequest
    {
        public int? MaNV { get; set; }
        public string? LyDo { get; set; }
    }

    public class LowStockAlertDto
    {
        public int MaNL { get; set; }
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        public decimal SoLuongTon { get; set; }
        public decimal MucToiThieu { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class OrderApprovalResultDto
    {
        public OrderDto Order { get; set; } = new();
        public List<LowStockAlertDto> LowStockWarnings { get; set; } = new();
    }

    // ==================== HỖ TRỢ KHÁCH HÀNG (UC11) ====================

    public class SupportResolvedEvent
    {
        public int MaYC { get; set; }
        public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
    }

    // ==================== HÓA ĐƠN CHI TIẾT TRONG BÁO CÁO (UC17) ====================

    public class PaidInvoiceRowDto
    {
        public int MaHD { get; set; }
        public DateTime NgayLap { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string KhachHang { get; set; } = "Khách lẻ";
        public string ThuNgan { get; set; } = "-";
        public decimal TongTien { get; set; }
        public decimal TienGiam { get; set; }
        public decimal ThucThu { get; set; }
        public string PhuongThucTT { get; set; } = string.Empty;
        public string? MaKM { get; set; }
    }
}
