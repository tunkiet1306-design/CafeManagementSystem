namespace CafeShared.DTOs
{
    public class ShiftReconciliationDto
    {
        public int MaGiaoCa { get; set; }
        public int? MaChamCong { get; set; }
        public int MaNV { get; set; }
        public string TenNV { get; set; } = string.Empty;
        public string ChucVu { get; set; } = string.Empty;
        public string TenCa { get; set; } = string.Empty;
        public DateTime ThoiGianMo { get; set; }
        public DateTime? ThoiGianDong { get; set; }

        public decimal QuyDauCa { get; set; }
        public decimal DoanhThuTienMat { get; set; }
        public decimal DoanhThuVietQR { get; set; }
        public decimal DoanhThuVnPay { get; set; }
        public decimal TongDoanhThu { get; set; }
        public decimal TongGiamGia { get; set; }

        public int SoDonDaThanhToan { get; set; }
        public int SoDonHuy { get; set; }
        public int SoDonTienMat { get; set; }
        public int SoDonVietQR { get; set; }
        public int SoDonVnPay { get; set; }

        public decimal TienMatKyVong { get; set; }
        public decimal? TienMatThucTe { get; set; }
        public decimal? ChenhLech { get; set; }

        public string TrangThai { get; set; } = "DangMo"; // DangMo | DaChot
        public string? GhiChu { get; set; }
        public string? NguoiNhanCa { get; set; }
    }

    public class ShiftReconciliationCurrentDto
    {
        public ShiftReconciliationDto? CurrentOpenSession { get; set; }
        public ShiftReconciliationDto? LastClosedSession { get; set; }
        public decimal SuggestedOpeningFloat { get; set; } = 500000m;
        public string SuggestedShiftName { get; set; } = "Ca Sáng";
    }

    public class OpenShiftCashSessionRequest
    {
        public decimal QuyDauCa { get; set; }
        public string? TenCa { get; set; }
        public string? GhiChu { get; set; }
    }

    public class CloseShiftCashSessionRequest
    {
        public int? MaGiaoCa { get; set; }
        public decimal TienMatThucTe { get; set; }
        public string? NguoiNhanCa { get; set; }
        public string? GhiChu { get; set; }
    }
}
