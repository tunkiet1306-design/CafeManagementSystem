namespace CafeShared.DTOs
{
    // ==================== UC16: THỰC ĐƠN, DANH MỤC, TOPPING & CÔNG THỨC ====================

    public class UpsertCategoryRequest
    {
        public string TenDM { get; set; } = string.Empty;
    }

    public class UpsertMenuItemRequest
    {
        public string TenMon { get; set; } = string.Empty;
        public decimal DonGia { get; set; }
        public int MaDM { get; set; }
        public string? HinhAnh { get; set; }
        public string TrangThai { get; set; } = "ConHang"; // ConHang | HetHang | NgungKinhDoanh
    }

    public class DeleteMenuItemResult
    {
        public bool IsSoftDeleted { get; set; }
        public string TrangThaiMoi { get; set; } = string.Empty;
    }

    public class UpsertToppingRequest
    {
        public string TenTopping { get; set; } = string.Empty;
        public decimal DonGia { get; set; }
        public List<int>? CategoryIds { get; set; }
    }

    public class RecipeItemDto
    {
        public int MaNL { get; set; }
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        public decimal SoLuongCan { get; set; }
    }

    public class RecipeItemInput
    {
        public int MaNL { get; set; }
        public decimal SoLuongCan { get; set; }
    }

    public class SaveRecipeRequest
    {
        public List<RecipeItemInput> Items { get; set; } = new();
    }

    // ==================== UC17: KHO NGUYÊN LIỆU & PHIẾU NHẬP/XUẤT ====================

    public class IngredientDto
    {
        public int MaNL { get; set; }
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        public decimal SoLuongTon { get; set; }
        public decimal MucToiThieu { get; set; }
        public bool IsLowStock { get; set; }
    }

    public class UpsertIngredientRequest
    {
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        public decimal SoLuongTon { get; set; }
        public decimal MucToiThieu { get; set; }
    }

    public class CreateStockSlipRequest
    {
        public int MaNL { get; set; }
        public string LoaiPhieu { get; set; } = "Nhap"; // Nhap | Xuat
        public decimal SoLuong { get; set; }
        public string? GhiChu { get; set; }
        public int MaNV { get; set; }
    }

    public class StockSlipDto
    {
        public int MaPhieu { get; set; }
        public DateTime NgayLap { get; set; }
        public string LoaiPhieu { get; set; } = string.Empty;
        public decimal SoLuong { get; set; }
        public string? GhiChu { get; set; }
        public int MaNV { get; set; }
        public string TenNV { get; set; } = string.Empty;
        public int MaNL { get; set; }
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
    }

    // ==================== UC18: NHÂN SỰ & PHÂN QUYỀN RBAC ====================

    public class StaffDto
    {
        public int MaNV { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public string SDT { get; set; } = string.Empty;
        public string ChucVu { get; set; } = string.Empty;
        public int RoleID { get; set; }
        public string Username { get; set; } = string.Empty;
        public string? CaLamViec { get; set; }
        public bool TrangThai { get; set; }
    }

    public class UpsertStaffRequest
    {
        public string HoTen { get; set; } = string.Empty;
        public string SDT { get; set; } = string.Empty;
        public string ChucVu { get; set; } = string.Empty;
        public int RoleID { get; set; } = 2; // 1: Quản lý, 2: Thu ngân, 3: Pha chế
        public string Username { get; set; } = string.Empty;
        public string? Password { get; set; }
        public string? CaLamViec { get; set; }
        public bool TrangThai { get; set; } = true;
    }

    public class ToggleStaffStatusRequest
    {
        public bool TrangThai { get; set; }
        public int CurrentAdminId { get; set; }
    }

    public class UpdateStaffRoleRequest
    {
        public int RoleID { get; set; }
        public string? ChucVu { get; set; }
        public int CurrentAdminId { get; set; }
    }

    // ==================== UC19: KHUYẾN MÃI / VOUCHER ====================

    public class PromoDto
    {
        public string MaKM { get; set; } = string.Empty;
        public string TenKM { get; set; } = string.Empty;
        public int PhanTramGiam { get; set; }
        public decimal DonToiThieu { get; set; }
        public int SoLuongConLai { get; set; }
        public DateTime NgayBatDau { get; set; }
        public DateTime NgayKetThuc { get; set; }
    }

    public class UpsertPromoRequest
    {
        public string MaKM { get; set; } = string.Empty;
        public string TenKM { get; set; } = string.Empty;
        public int PhanTramGiam { get; set; }
        public decimal DonToiThieu { get; set; }
        public int SoLuongConLai { get; set; }
        public DateTime NgayBatDau { get; set; }
        public DateTime NgayKetThuc { get; set; }
    }

    // ==================== UC20: THỐNG KÊ DOANH THU & TOP MÓN ====================

    public class DailyRevenuePoint
    {
        public DateTime Date { get; set; }
        public string Label { get; set; } = string.Empty;
        public decimal Revenue { get; set; }
        public int OrderCount { get; set; }
    }

    public class TopSellingItemDto
    {
        public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        public int TongSoLuong { get; set; }
        public decimal DoanhThuMon { get; set; }
    }

    public class RevenueReportDto
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public decimal TongDoanhThu { get; set; }
        public int TongSoDon { get; set; }
        public decimal GiaTriTrungBinh { get; set; }
        public decimal TongTienGiam { get; set; }
        public List<DailyRevenuePoint> DailyRevenues { get; set; } = new();
        public List<TopSellingItemDto> TopSellingItems { get; set; } = new();
        public List<PaidInvoiceRowDto> PaidInvoices { get; set; } = new();
    }
}

