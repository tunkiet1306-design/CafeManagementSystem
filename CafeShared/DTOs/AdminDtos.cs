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
        public string? NhaCungCap { get; set; }
        public decimal DonGiaNhap { get; set; }
        public decimal GiaTriTonKho { get; set; }

        // Dự báo hết hàng thông minh (Smart Restock Forecast 7 ngày)
        public decimal TieuThu7Ngay { get; set; }
        public decimal TieuThuBinhQuanNgay { get; set; }
        public double? SoNgayConLai { get; set; }
        public string MucDoKhanCap { get; set; } = "AnToan"; // KhanCap | CanhBao | ChuY | AnToan
        public string NhanDuBao { get; set; } = "Ổn định";
        public decimal GoiYNhapThem { get; set; }
        public decimal ChiPhiNhapDuKien { get; set; }
    }

    public class UpsertIngredientRequest
    {
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        public decimal SoLuongTon { get; set; }
        public decimal MucToiThieu { get; set; }
        public string? NhaCungCap { get; set; }
        public decimal DonGiaNhap { get; set; }
    }

    public class CreateStockSlipRequest
    {
        public int MaNL { get; set; }
        public string LoaiPhieu { get; set; } = "Nhap"; // Nhap | Xuat
        public decimal SoLuong { get; set; }
        public decimal? DonGiaNhap { get; set; }
        public string? GhiChu { get; set; }
        public int MaNV { get; set; }
    }

    public class StockSlipDto
    {
        public int MaPhieu { get; set; }
        public DateTime NgayLap { get; set; }
        public string LoaiPhieu { get; set; } = string.Empty;
        public decimal SoLuong { get; set; }
        public decimal DonGiaNhap { get; set; }
        public decimal ThanhTien { get; set; }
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
        public decimal LuongTheoCa { get; set; } = 200000m;
        public decimal LuongTheoGio { get; set; } = 30000m;
        public bool TrangThai { get; set; }
        public bool IsOnline { get; set; }
        public bool IsInShift { get; set; }
        public int? CurrentShiftId { get; set; }
        public string? CurrentShiftName { get; set; }
        public DateTime? CurrentCheckInTime { get; set; }
        public string ActivityStatusText { get; set; } = "Không hoạt động";
        public bool HasRegisteredFace { get; set; }
        public DateTime? FaceRegisteredAt { get; set; }
        public int RegisteredFaceCount { get; set; }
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
        public decimal LuongTheoCa { get; set; } = 200000m;
        public decimal LuongTheoGio { get; set; } = 30000m;
        public bool TrangThai { get; set; } = true;
    }

    public class StaffStatusChangedEvent
    {
        public int MaNV { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public int? RoleID { get; set; }
        public string? ChucVu { get; set; }
        public bool TrangThai { get; set; }
        public bool IsOnline { get; set; }
        public bool IsInShift { get; set; }
        public string ActivityStatusText { get; set; } = "Không hoạt động";
        public string? EventMessage { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public bool? HasRegisteredFace { get; set; }
        public int? RegisteredFaceCount { get; set; }
    }

    public class SessionRevokedEvent
    {
        public int MaNV { get; set; }
        public string Reason { get; set; } = string.Empty;
        public bool IsLocked { get; set; }
        public int? NewRoleId { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    // ==================== CHẤM CÔNG CA LÀM & NHẬN DIỆN KHUÔN MẶT ====================

    public class RegisterFaceRequest
    {
        public string? AnhKhuonMatBase64 { get; set; }
        public string PhotoSource { get; set; } = "Webcam"; // "Webcam" | "Upload"
        public string? GhiChuGoc { get; set; }
        public bool ReplaceExisting { get; set; }
    }

    public class BatchRegisterFaceRequest
    {
        public List<RegisterFaceRequest> Samples { get; set; } = new();
        public bool ReplaceExisting { get; set; }
    }

    public class StaffFaceSampleDto
    {
        public int MaMau { get; set; }
        public string NguonAnh { get; set; } = "Webcam";
        public string? GhiChuGoc { get; set; }
        public double DoTinCay { get; set; }
        public DateTime NgayTao { get; set; }
        public string? AnhMauBase64 { get; set; }
    }

    public class StaffFaceProfileDto
    {
        public int MaNV { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public bool HasRegisteredFace { get; set; }
        public DateTime? NgayDangKy { get; set; }
        public string? ModelVersion { get; set; }
        public string? AnhKhuonMatMauBase64 { get; set; }
        public int SampleCount { get; set; }
        public int MaxSamples { get; set; } = 5;
        public List<StaffFaceSampleDto> Samples { get; set; } = new();
    }

    public class ShiftCheckInRequest
    {
        public string TenCa { get; set; } = "Ca Sáng";
        public string? AnhKhuonMatBase64 { get; set; }
        public List<string>? LivenessFramesBase64 { get; set; }
        public string? LivenessChallenge { get; set; }
        public string PhotoSource { get; set; } = "Webcam"; // "Webcam" | "Upload"
        public string? GhiChu { get; set; }
    }

    public class ShiftCheckOutRequest
    {
        public int? MaChamCong { get; set; }
        public string? AnhKhuonMatBase64 { get; set; }
        public List<string>? LivenessFramesBase64 { get; set; }
        public string? LivenessChallenge { get; set; }
        public string PhotoSource { get; set; } = "Webcam"; // "Webcam" | "Upload"
        public string? GhiChu { get; set; }
    }

    public class UpdateShiftBonusRequest
    {
        public decimal TienThuong { get; set; }
        public string? GhiChuQuanLy { get; set; }
    }

    public class ForceCheckOutShiftRequest
    {
        public DateTime? ThoiGianCheckOut { get; set; }
        public string? GhiChuQuanLy { get; set; }
    }

    public class ShiftAttendanceDto
    {
        public int MaChamCong { get; set; }
        public int MaNV { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public string ChucVu { get; set; } = string.Empty;
        public int RoleID { get; set; }
        public DateTime NgayLam { get; set; }
        public string TenCa { get; set; } = string.Empty;
        public string GioBatDauCa { get; set; } = string.Empty;
        public string GioKetThucCa { get; set; } = string.Empty;
        public DateTime ThoiGianCheckIn { get; set; }
        public DateTime? ThoiGianCheckOut { get; set; }
        public string TrangThaiCheckIn { get; set; } = string.Empty;
        public int SoPhutTre { get; set; }
        public string? TrangThaiCheckOut { get; set; }
        public int SoPhutLamThucTe { get; set; }
        public decimal DonGiaGio { get; set; }
        public decimal LuongCa { get; set; }
        public decimal TienThuong { get; set; }
        public string? GhiChuQuanLy { get; set; }
        public bool HasCheckInPhoto { get; set; }
        public bool HasCheckOutPhoto { get; set; }
        public string? AnhCheckInBase64 { get; set; }
        public string? AnhCheckOutBase64 { get; set; }
        public double? DoTuongDongCheckIn { get; set; }
        public double? DoTuongDongCheckOut { get; set; }
        public string? TrangThaiXacThucCheckIn { get; set; }
        public string? TrangThaiXacThucCheckOut { get; set; }
    }

    public class StaffCurrentShiftDto
    {
        public bool IsInShift { get; set; }
        public ShiftAttendanceDto? ActiveShift { get; set; }
        public string DefaultShiftName { get; set; } = "Ca Sáng";
        public decimal LuongTheoCa { get; set; }
        public decimal LuongTheoGio { get; set; }
        public int ShiftsThisMonth { get; set; }
        public decimal EstimatedSalaryThisMonth { get; set; }
        public bool HasRegisteredFace { get; set; }
        public DateTime? FaceRegisteredAt { get; set; }
        public bool FaceVerificationEnabled { get; set; } = true;
        public bool AllowPhotoUploadFallback { get; set; }
        public bool RequireLivenessForWebcam { get; set; }
        public string? LivenessChallenge { get; set; }
        public string? LivenessInstruction { get; set; }
    }

    public class StaffPayrollSummaryDto
    {
        public int MaNV { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public string ChucVu { get; set; } = string.Empty;
        public string? CaLamViec { get; set; }
        public decimal LuongTheoCa { get; set; }
        public decimal LuongTheoGio { get; set; }
        public int SoCaLam { get; set; }
        public int TongPhutLamThucTe { get; set; }
        public int SoCaDungGioHoacSom { get; set; }
        public int SoCaDiTre { get; set; }
        public int SoCaChuaCheckOut { get; set; }
        public decimal TongLuongCa { get; set; }
        public decimal TongThuong { get; set; }
        public decimal TongThucLanh { get; set; }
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

    public class UpdateFacePolicyRequest
    {
        public bool? Enabled { get; set; }
        public bool? AllowUploadForAllStaff { get; set; }
        public bool? RequireLiveness { get; set; }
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
        public decimal GiaVonMon { get; set; }
        public decimal LoiNhuanGopMon { get; set; }
    }

    public class RevenueReportDto
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string ShiftFilter { get; set; } = "Tất cả";
        public decimal TongDoanhThu { get; set; }
        public int TongSoDon { get; set; }
        public decimal GiaTriTrungBinh { get; set; }
        public decimal TongTienGiam { get; set; }
        public decimal TongGiaVonNguyenLieu { get; set; }
        public decimal LoiNhuanGop { get; set; }
        public decimal TyLeGiaVonPhanTram { get; set; }
        public decimal TongLuongNhanVien { get; set; }
        public decimal TongThuongNhanVien { get; set; }
        public decimal LoiNhuanRong { get; set; }
        public decimal LoiNhuanUocTinh { get; set; }
        public List<DailyRevenuePoint> DailyRevenues { get; set; } = new();
        public List<TopSellingItemDto> TopSellingItems { get; set; } = new();
        public List<PaidInvoiceRowDto> PaidInvoices { get; set; } = new();
        public List<StaffPayrollSummaryDto> StaffPayrolls { get; set; } = new();
    }
}

