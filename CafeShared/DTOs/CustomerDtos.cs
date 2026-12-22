using CafeShared.Constants;

namespace CafeShared.DTOs
{
    public class SelectTableRequest
    {
        public int MaBan { get; set; }
        public int MaKH { get; set; }
    }

    public class TableStatusChangedEvent
    {
        public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string TrangThai { get; set; } = string.Empty;
    }

    public class TableSessionEndedEvent
    {
        public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    public class TableTransferredEvent
    {
        public int FromMaBan { get; set; }
        public string FromTenBan { get; set; } = string.Empty;
        public int ToMaBan { get; set; }
        public string ToTenBan { get; set; } = string.Empty;
        public bool IsMerge { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public class CartItemRequest
    {
        public int MaMon { get; set; }
        public int SoLuong { get; set; }
        public string Size { get; set; } = "M"; // M (+0đ), L (+5.000đ)
        public string MucDa { get; set; } = "100% đá";
        public string MucDuong { get; set; } = "100% đường";
        public List<int> ToppingIds { get; set; } = new();
        public string? GhiChuThem { get; set; }
    }

    public class PlaceOrderRequest
    {
        public int? MaBan { get; set; }
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public int? MaKH { get; set; }
        public List<CartItemRequest> Items { get; set; } = new();
    }

    public class OrderItemDto
    {
        public int MaCTHD { get; set; }
        public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        public int SoLuong { get; set; }
        public decimal DonGia { get; set; }
        public decimal GiaTopping { get; set; }
        public decimal ThanhTien => (DonGia + GiaTopping) * SoLuong;
        public string? GhiChu { get; set; }
    }

    public class OrderDto
    {
        public int MaHD { get; set; }
        public DateTime NgayLap { get; set; }
        public int? MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public int? MaKH { get; set; }
        public string? TenKH { get; set; }
        public decimal TongTien { get; set; }
        public decimal TienGiam { get; set; }
        public string TrangThaiDon { get; set; } = string.Empty;
        public string? PhuongThucTT { get; set; }
        public int ThoiGianDuKienPhut { get; set; }
        public DateTime? ThoiGianDuKienXong { get; set; }
        public bool DaPhaCheXong { get; set; }
        public List<OrderItemDto> Items { get; set; } = new();
    }

    public class OrderStatusChangedEvent
    {
        public int MaHD { get; set; }
        public int? MaBan { get; set; }
        public int? MaKH { get; set; }
        public string LoaiDon { get; set; } = OrderTypes.TaiQuan;
        public string TrangThaiDon { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int? ThoiGianDuKienPhut { get; set; }
        public DateTime? ThoiGianDuKienXong { get; set; }
        public bool DaPhaCheXong { get; set; }
        public bool RequiresRefresh { get; set; }
    }

    public class SupportRequestCreateDto
    {
        public int MaBan { get; set; }
        public string NoiDungYeuCau { get; set; } = string.Empty;
        public List<string>? DanhSachYeuCau { get; set; }
    }

    public class SupportRequestDto
    {
        public int MaYC { get; set; }
        public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string NoiDungYeuCau { get; set; } = string.Empty;
        public DateTime ThoiGianGui { get; set; }
        public string TrangThai { get; set; } = string.Empty;
    }
}