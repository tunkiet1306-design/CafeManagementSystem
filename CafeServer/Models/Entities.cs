using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CafeServer.Models
{
    public class Entities
    {

    }

    [Table("KHACHHANG")]
    public class KhachHang
    {
        [Key] public int MaKH { get; set; }
        public string TenKH { get; set; } = string.Empty;
        public string SDT { get; set; } = string.Empty;
        public int DiemTichLuy { get; set; } = 0;
        public string Email { get; set; } = string.Empty;
        public string MatKhau { get; set; } = string.Empty;
        public string HangThanhVien { get; set; } = "Thành viên";
    }

    [Table("NHANVIEN")]
    public class NhanVien
    {
        [Key] public int MaNV { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public string SDT { get; set; } = string.Empty;
        public string ChucVu { get; set; } = string.Empty;
        public int RoleID { get; set; } = 2; // 1: Quản lý, 2: Thu ngân, 3: Pha chế
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string? CaLamViec { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal LuongTheoCa { get; set; } = 120000m;
        [Column(TypeName = "decimal(18,2)")] public decimal LuongTheoGio { get; set; } = 30000m;
        public bool TrangThai { get; set; } = true;
    }

    [Table("CHAMCONG_CA")]
    public class ChamCongCa
    {
        [Key] public int MaChamCong { get; set; }
        public int MaNV { get; set; }
        public DateTime NgayLam { get; set; } = DateTime.Today;
        public string TenCa { get; set; } = "Ca Sáng";
        public string GioBatDauCa { get; set; } = "07:00";
        public string GioKetThucCa { get; set; } = "12:00";
        public DateTime ThoiGianCheckIn { get; set; } = DateTime.Now;
        public DateTime? ThoiGianCheckOut { get; set; }
        public string? AnhCheckIn { get; set; }
        public string? AnhCheckOut { get; set; }
        public string TrangThaiCheckIn { get; set; } = "Đúng giờ";
        public int SoPhutTre { get; set; }
        public string? TrangThaiCheckOut { get; set; }
        public int SoPhutLamThucTe { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DonGiaGio { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal LuongCa { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal TienThuong { get; set; }
        public string? GhiChuQuanLy { get; set; }
        public double? DoTuongDongCheckIn { get; set; }
        public double? DoTuongDongCheckOut { get; set; }
        public string? TrangThaiXacThucCheckIn { get; set; }
        public string? TrangThaiXacThucCheckOut { get; set; }

        [ForeignKey("MaNV")] public NhanVien? NhanVien { get; set; }
    }

    [Table("NHANVIEN_KHUONMAT")]
    public class NhanVienKhuonMat
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int MaNV { get; set; }
        public byte[] FaceEmbedding { get; set; } = Array.Empty<byte>();
        public string AnhKhuonMatMau { get; set; } = string.Empty;
        public string ModelVersion { get; set; } = "ArcFace-LResNet100E-IR-int8-v2-DualWB";
        public int SoAnhMau { get; set; } = 1;
        public DateTime NgayDangKy { get; set; } = DateTime.Now;
        public int? NguoiDangKyMaNV { get; set; }

        [ForeignKey("MaNV")] public NhanVien? NhanVien { get; set; }
    }

    [Table("NHANVIEN_KHUONMAT_MAU")]
    public class NhanVienKhuonMatMau
    {
        [Key] public int MaMau { get; set; }
        public int MaNV { get; set; }
        public byte[] FaceEmbedding { get; set; } = Array.Empty<byte>();
        public string AnhMau { get; set; } = string.Empty;
        public string NguonAnh { get; set; } = "Webcam";
        public string? GhiChuGoc { get; set; }
        public double DoTinCay { get; set; } = 1.0;
        public string ModelVersion { get; set; } = "ArcFace-LResNet100E-IR-int8-v2-DualWB";
        public DateTime NgayTao { get; set; } = DateTime.Now;
        public int? NguoiTaoMaNV { get; set; }

        [ForeignKey("MaNV")] public NhanVien? NhanVien { get; set; }
    }

    [Table("BAN")]
    public class Ban
    {
        [Key] public int MaBan { get; set; }
        public string TenBan { get; set; } = string.Empty;
        public string TrangThai { get; set; } = "Trong";
    }

    [Table("DATBAN")]
    public class DatBan
    {
        [Key] public int MaDatBan { get; set; }
        public string GioDat { get; set; } = string.Empty;
        public DateTime NgayDat { get; set; } = DateTime.Now;
        public int MaKH { get; set; }
        public int MaBan { get; set; }
    }

    [Table("DANHMUCMON")]
    public class DanhMucMon
    {
        [Key] public int MaDM { get; set; }
        public string TenDM { get; set; } = string.Empty;
    }

    [Table("NGUYENLIEU")]
    public class NguyenLieu
    {
        [Key] public int MaNL { get; set; }
        public string TenNL { get; set; } = string.Empty;
        public string DonViTinh { get; set; } = string.Empty;
        [Column(TypeName = "decimal(18,2)")] public decimal SoLuongTon { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal MucToiThieu { get; set; }
        public string? NhaCungCap { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DonGiaNhap { get; set; }
    }

    [Table("MONAN")]
    public class MonAn
    {
        [Key] public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        [Column(TypeName = "decimal(18,2)")] public decimal DonGia { get; set; }
        public int MaDM { get; set; }
        [ForeignKey("MaDM")] public DanhMucMon? DanhMuc { get; set; }
        public string? HinhAnh { get; set; }
        public string TrangThai { get; set; } = "ConHang";
    }

    [Table("TOPPING")]
    public class Topping
    {
        [Key] public int MaTopping { get; set; }
        public string TenTopping { get; set; } = string.Empty;
        [Column(TypeName = "decimal(18,2)")] public decimal DonGia { get; set; }
    }

    [Table("CONGTHUCDINHLUONG")]
    public class CongThucDinhLuong
    {
        public int MaMon { get; set; }
        public int MaNL { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal SoLuongCan { get; set; }
        [ForeignKey("MaMon")] public MonAn? MonAn { get; set; }
        [ForeignKey("MaNL")] public NguyenLieu? NguyenLieu { get; set; }
    }

    [Table("NGUYENLIEU_TOPPING")]
    public class NguyenLieuTopping
    {
        public int MaNL { get; set; }
        public int MaTopping { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal SoLuongCan { get; set; }
        [ForeignKey("MaNL")] public NguyenLieu? NguyenLieu { get; set; }
        [ForeignKey("MaTopping")] public Topping? Topping { get; set; }
    }

    [Table("DANHMUC_TOPPING")]
    public class DanhMucTopping
    {
        public int MaDM { get; set; }
        public int MaTopping { get; set; }
        [ForeignKey("MaDM")] public DanhMucMon? DanhMuc { get; set; }
        [ForeignKey("MaTopping")] public Topping? Topping { get; set; }
    }

    [Table("PHIEUKHO")]
    public class PhieuKho
    {
        [Key] public int MaPhieu { get; set; }
        public DateTime NgayLap { get; set; } = DateTime.Now;
        public string LoaiPhieu { get; set; } = "Nhap";
        [Column(TypeName = "decimal(18,2)")] public decimal SoLuong { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DonGiaNhap { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal ThanhTien { get; set; }
        public string? GhiChu { get; set; }
        public int MaNV { get; set; }
        public int MaNL { get; set; }
    }

    [Table("KHUYENMAI")]
    public class KhuyenMai
    {
        [Key] public string MaKM { get; set; } = string.Empty;
        public string TenKM { get; set; } = string.Empty;
        public int PhanTramGiam { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DonToiThieu { get; set; }
        public int SoLuongConLai { get; set; }
        public DateTime NgayBatDau { get; set; }
        public DateTime NgayKetThuc { get; set; }
    }

    [Table("HOADON")]
    public class HoaDon
    {
        [Key] public int MaHD { get; set; }
        public DateTime NgayLap { get; set; } = DateTime.Now;
        [Column(TypeName = "decimal(18,2)")] public decimal TongTien { get; set; }
        public int? MaNV { get; set; }
        public int? MaKH { get; set; }
        public int? MaBan { get; set; }
        public string LoaiDon { get; set; } = "TaiQuan";
        public string? MaKM { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal TienGiam { get; set; }
        public string TrangThaiDon { get; set; } = "ChoXacNhan";
        public string? PhuongThucTT { get; set; }
        public string? MaGiaoDich { get; set; }
        public int? ThoiGianDuKienPhut { get; set; }
        public bool DaPhaCheXong { get; set; } = false;

        [ForeignKey("MaBan")] public Ban? Ban { get; set; }
        [ForeignKey("MaKH")] public KhachHang? KhachHang { get; set; }
        public List<ChiTietHoaDon> ChiTietHoaDons { get; set; } = new();
    }

    [Table("CHITIETHOADON")]
    public class ChiTietHoaDon
    {
        [Key] public int MaCTHD { get; set; }
        public int MaHD { get; set; }
        public int MaMon { get; set; }
        public int SoLuong { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DonGia { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal GiaTopping { get; set; }
        public string? GhiChu { get; set; }

        [ForeignKey("MaHD")] public HoaDon? HoaDon { get; set; }
        [ForeignKey("MaMon")] public MonAn? MonAn { get; set; }
    }

    [Table("YEUCAUHOTRO")]
    public class YeuCauHoTro
    {
        [Key] public int MaYC { get; set; }
        public string NoiDungYeuCau { get; set; } = string.Empty;
        public DateTime ThoiGianGui { get; set; } = DateTime.Now;
        public string TrangThai { get; set; } = "ChoXuLy";
        public int MaBan { get; set; }
        [ForeignKey("MaBan")] public Ban? Ban { get; set; }
    }

    [Table("OTP_XACTHUC")]
    public class OtpXacThuc
    {
        [Key] public int Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string MaOTP { get; set; } = string.Empty;
        public string LoaiOTP { get; set; } = string.Empty;
        public DateTime ThoiGianHetHan { get; set; }
        public bool DaSuDung { get; set; } = false;
    }

    [Table("THONGBAO")]
    public class ThongBao
    {
        [Key] public int MaTB { get; set; }
        public string TargetScope { get; set; } = "QuanLy"; // Admin | QuanLy | KDS | Customer
        public int? TargetUserId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Kind { get; set; } = "Info"; // Info | Success | Warning | Urgent
        public string? TargetTab { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    [Table("THONGBAO_TRANGTHAI_USER")]
    public class ThongBaoTrangThaiUser
    {
        public string UserType { get; set; } = "Staff"; // Staff | Customer
        public int UserId { get; set; }
        public int LastReadId { get; set; }
        public int ClearedBeforeId { get; set; }
    }

    [Table("THONGBAO_DADOC")]
    public class ThongBaoDaDoc
    {
        public string UserType { get; set; } = "Staff"; // Staff | Customer
        public int UserId { get; set; }
        public int MaTB { get; set; }
    }

    [Table("PHIEN_THANHTOAN_QR")]
    public class PhienThanhToanQr
    {
        [Key]
        public string TxnRef { get; set; } = string.Empty;
        public string Provider { get; set; } = "SePay";
        public int? MaBan { get; set; }
        public int? TargetOrderId { get; set; }
        public int? MaNV { get; set; }
        public int? CreatedByCustomerId { get; set; }
        public string? MaKM { get; set; }
        public int DiemSuDung { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal ExpectedAmount { get; set; }
        public string? OrderIdsJson { get; set; }
        public string? SplitItemsJson { get; set; }
        public string Status { get; set; } = "Pending"; // Pending | Processing | Completed | Failed | Cancelled
        public int RetryCount { get; set; }
        public string? LastError { get; set; }
        public string? ReceiptJson { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime UpdatedAt { get; set; } = DateTime.Now;
    }

    [Table("GIAOCA_DOISOAT")]
    public class GiaoCaDoiSoat
    {
        [Key] public int MaGiaoCa { get; set; }
        public int? MaChamCong { get; set; }
        public int MaNV { get; set; }
        public string TenCa { get; set; } = "Ca Sáng";
        public DateTime ThoiGianMo { get; set; } = DateTime.Now;
        public DateTime? ThoiGianDong { get; set; }

        [Column(TypeName = "decimal(18,2)")] public decimal QuyDauCa { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DoanhThuTienMat { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DoanhThuVietQR { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal DoanhThuVnPay { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal TongDoanhThu { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal TongGiamGia { get; set; }

        public int SoDonDaThanhToan { get; set; }
        public int SoDonHuy { get; set; }

        [Column(TypeName = "decimal(18,2)")] public decimal TienMatKyVong { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal? TienMatThucTe { get; set; }
        [Column(TypeName = "decimal(18,2)")] public decimal? ChenhLech { get; set; }

        public string TrangThai { get; set; } = "DangMo"; // DangMo | DaChot
        public string? GhiChu { get; set; }
        public string? NguoiNhanCa { get; set; }

        [ForeignKey("MaNV")] public NhanVien? NhanVien { get; set; }
        [ForeignKey("MaChamCong")] public ChamCongCa? ChamCongCa { get; set; }
    }
}
