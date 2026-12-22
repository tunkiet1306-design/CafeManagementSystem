using CafeServer.Models;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Data
{
    public class CafeDbContext : DbContext
    {
        public CafeDbContext(DbContextOptions<CafeDbContext> options) : base(options) { }

        public DbSet<KhachHang> KhachHangs => Set<KhachHang>();
        public DbSet<NhanVien> NhanViens => Set<NhanVien>();
        public DbSet<NhanVienKhuonMat> NhanVienKhuonMats => Set<NhanVienKhuonMat>();
        public DbSet<NhanVienKhuonMatMau> NhanVienKhuonMatMaus => Set<NhanVienKhuonMatMau>();
        public DbSet<ChamCongCa> ChamCongCas => Set<ChamCongCa>();
        public DbSet<Ban> Bans => Set<Ban>();
        public DbSet<DatBan> DatBans => Set<DatBan>();
        public DbSet<DanhMucMon> DanhMucMons => Set<DanhMucMon>();
        public DbSet<NguyenLieu> NguyenLieus => Set<NguyenLieu>();
        public DbSet<MonAn> MonAns => Set<MonAn>();
        public DbSet<Topping> Toppings => Set<Topping>();
        public DbSet<CongThucDinhLuong> CongThucDinhLuongs => Set<CongThucDinhLuong>();
        public DbSet<NguyenLieuTopping> NguyenLieuToppings => Set<NguyenLieuTopping>();
        public DbSet<DanhMucTopping> DanhMucToppings => Set<DanhMucTopping>();
        public DbSet<PhieuKho> PhieuKhos => Set<PhieuKho>();
        public DbSet<KhuyenMai> KhuyenMais => Set<KhuyenMai>();
        public DbSet<HoaDon> HoaDons => Set<HoaDon>();
        public DbSet<ChiTietHoaDon> ChiTietHoaDons => Set<ChiTietHoaDon>();
        public DbSet<YeuCauHoTro> YeuCauHoTros => Set<YeuCauHoTro>();
        public DbSet<OtpXacThuc> OtpXacThucs => Set<OtpXacThuc>();
        public DbSet<ThongBao> ThongBaos => Set<ThongBao>();
        public DbSet<ThongBaoTrangThaiUser> ThongBaoTrangThaiUsers => Set<ThongBaoTrangThaiUser>();
        public DbSet<ThongBaoDaDoc> ThongBaoDaDocs => Set<ThongBaoDaDoc>();
        public DbSet<PhienThanhToanQr> PhienThanhToanQrs => Set<PhienThanhToanQr>();
        public DbSet<GiaoCaDoiSoat> GiaoCaDoiSoats => Set<GiaoCaDoiSoat>();
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CongThucDinhLuong>()
                .HasKey(x => new { x.MaMon, x.MaNL });

            modelBuilder.Entity<NguyenLieuTopping>()
                .HasKey(x => new { x.MaNL, x.MaTopping });

            modelBuilder.Entity<DanhMucTopping>()
                .HasKey(x => new { x.MaDM, x.MaTopping });

            modelBuilder.Entity<ThongBaoTrangThaiUser>()
                .HasKey(x => new { x.UserType, x.UserId });

            modelBuilder.Entity<ThongBaoDaDoc>()
                .HasKey(x => new { x.UserType, x.UserId, x.MaTB });

            base.OnModelCreating(modelBuilder);
        }
    }
}
