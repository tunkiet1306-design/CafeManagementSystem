namespace CafeShared.DTOs
{
    public class PosTableDetailDto
    {
        public TableDto Table { get; set; } = new();
        public List<OrderDto> ActiveOrders { get; set; } = new();
        public int SoDonChoXacNhan { get; set; }
        public int SoDonDangPhaChe { get; set; }
        public int SoDonDaHoanThanh { get; set; }
        public decimal TongTienTamTinh { get; set; }
    }

    public class MoveTableRequest
    {
        public int FromMaBan { get; set; }
        public int ToMaBan { get; set; }
        public int MaNV { get; set; }
    }

    public class MergeTableRequest
    {
        public int SourceMaBan { get; set; }
        public int TargetMaBan { get; set; }
        public int MaNV { get; set; }
    }

    public class SplitTableItemDto
    {
        public int MaCTHD { get; set; }
        public int SoLuongTach { get; set; }
    }

    public class SplitTableRequest
    {
        public int SourceMaBan { get; set; }
        public int TargetMaBan { get; set; }
        public int MaNV { get; set; }
        public List<SplitTableItemDto> Items { get; set; } = new();
    }

    public class ForceReleaseTableRequest
    {
        public int MaNV { get; set; }
        public string? LyDo { get; set; }
    }

    public class TableOperationResultDto
    {
        public int SourceMaBan { get; set; }
        public int TargetMaBan { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class LowStockWarningEvent
    {
        public int MaNL { get; set; }
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        public decimal SoLuongTon { get; set; }
        public decimal MucToiThieu { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class ApproveOrderRequest
    {
        public int MaNV { get; set; }
    }

    public class CancelOrderRequest
    {
        public int MaNV { get; set; }
        public string? LyDo { get; set; }
    }

    public class OrderActionResultDto
    {
        public int MaHD { get; set; }
        public string TrangThaiDon { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public List<LowStockWarningEvent> LowStockWarnings { get; set; } = new();
    }

    public class ResolveSupportRequest
    {
        public int MaNV { get; set; }
    }
}
