using CafeServer.Models;
using CafeServer.Services;
using CafeShared.Constants;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Data
{
    public static class DatabaseInitializer
    {
        public static async Task InitializeAndSeedAsync(CafeDbContext db)
        {
            await EnsureSchemaAsync(db);
            await SeedDataAsync(db);
        }

        private static async Task EnsureSchemaAsync(CafeDbContext db)
        {
            const string ddl = @"
IF OBJECT_ID(N'[dbo].[BAN]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[BAN](
        [MaBan] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TenBan] NVARCHAR(50) NOT NULL,
        [TrangThai] NVARCHAR(30) NOT NULL DEFAULT N'Trong'
    );
END;

IF OBJECT_ID(N'[dbo].[DANHMUCMON]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DANHMUCMON](
        [MaDM] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TenDM] NVARCHAR(100) NOT NULL
    );
END;

IF OBJECT_ID(N'[dbo].[NGUYENLIEU]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[NGUYENLIEU](
        [MaNL] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TenNL] NVARCHAR(100) NOT NULL,
        [DonViTinh] NVARCHAR(30) NOT NULL,
        [SoLuongTon] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [MucToiThieu] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [NhaCungCap] NVARCHAR(120) NULL,
        [DonGiaNhap] DECIMAL(18,2) NOT NULL DEFAULT 0
    );
END;

IF OBJECT_ID(N'[dbo].[MONAN]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MONAN](
        [MaMon] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TenMon] NVARCHAR(120) NOT NULL,
        [DonGia] DECIMAL(18,2) NOT NULL,
        [MaDM] INT NOT NULL,
        [HinhAnh] NVARCHAR(255) NULL,
        [TrangThai] NVARCHAR(30) NOT NULL DEFAULT N'ConHang',
        CONSTRAINT [FK_MONAN_DANHMUCMON] FOREIGN KEY ([MaDM]) REFERENCES [dbo].[DANHMUCMON]([MaDM])
    );
END;

IF OBJECT_ID(N'[dbo].[TOPPING]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TOPPING](
        [MaTopping] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TenTopping] NVARCHAR(100) NOT NULL,
        [DonGia] DECIMAL(18,2) NOT NULL
    );
END;

IF OBJECT_ID(N'[dbo].[DANHMUC_TOPPING]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DANHMUC_TOPPING](
        [MaDM] INT NOT NULL,
        [MaTopping] INT NOT NULL,
        CONSTRAINT [PK_DANHMUC_TOPPING] PRIMARY KEY CLUSTERED ([MaDM] ASC, [MaTopping] ASC),
        CONSTRAINT [FK_DANHMUC_TOPPING_DANHMUC] FOREIGN KEY ([MaDM]) REFERENCES [dbo].[DANHMUCMON]([MaDM]) ON DELETE CASCADE,
        CONSTRAINT [FK_DANHMUC_TOPPING_TOPPING] FOREIGN KEY ([MaTopping]) REFERENCES [dbo].[TOPPING]([MaTopping]) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'[dbo].[CONGTHUCDINHLUONG]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CONGTHUCDINHLUONG](
        [MaMon] INT NOT NULL,
        [MaNL] INT NOT NULL,
        [SoLuongCan] DECIMAL(18,2) NOT NULL,
        CONSTRAINT [PK_CONGTHUCDINHLUONG] PRIMARY KEY CLUSTERED ([MaMon] ASC, [MaNL] ASC),
        CONSTRAINT [FK_CTDL_MONAN] FOREIGN KEY ([MaMon]) REFERENCES [dbo].[MONAN]([MaMon]) ON DELETE CASCADE,
        CONSTRAINT [FK_CTDL_NGUYENLIEU] FOREIGN KEY ([MaNL]) REFERENCES [dbo].[NGUYENLIEU]([MaNL])
    );
END;

IF OBJECT_ID(N'[dbo].[NGUYENLIEU_TOPPING]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[NGUYENLIEU_TOPPING](
        [MaNL] INT NOT NULL,
        [MaTopping] INT NOT NULL,
        [SoLuongCan] DECIMAL(18,2) NOT NULL,
        CONSTRAINT [PK_NGUYENLIEU_TOPPING] PRIMARY KEY CLUSTERED ([MaNL] ASC, [MaTopping] ASC),
        CONSTRAINT [FK_NLT_NGUYENLIEU] FOREIGN KEY ([MaNL]) REFERENCES [dbo].[NGUYENLIEU]([MaNL]),
        CONSTRAINT [FK_NLT_TOPPING] FOREIGN KEY ([MaTopping]) REFERENCES [dbo].[TOPPING]([MaTopping]) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'[dbo].[NHANVIEN]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[NHANVIEN](
        [MaNV] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [HoTen] NVARCHAR(100) NOT NULL,
        [SDT] NVARCHAR(20) NOT NULL,
        [ChucVu] NVARCHAR(50) NOT NULL,
        [RoleID] INT NOT NULL DEFAULT 2,
        [Username] NVARCHAR(50) NOT NULL UNIQUE,
        [Password] NVARCHAR(255) NOT NULL,
        [CaLamViec] NVARCHAR(50) NULL,
        [LuongTheoCa] DECIMAL(18,2) NOT NULL DEFAULT 120000,
        [LuongTheoGio] DECIMAL(18,2) NOT NULL DEFAULT 30000,
        [TrangThai] BIT NOT NULL DEFAULT 1
    );
END;

IF OBJECT_ID(N'[dbo].[CHAMCONG_CA]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CHAMCONG_CA](
        [MaChamCong] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [MaNV] INT NOT NULL,
        [NgayLam] DATE NOT NULL,
        [TenCa] NVARCHAR(50) NOT NULL,
        [GioBatDauCa] NVARCHAR(10) NOT NULL DEFAULT N'06:00',
        [GioKetThucCa] NVARCHAR(10) NOT NULL DEFAULT N'10:00',
        [ThoiGianCheckIn] DATETIME NOT NULL DEFAULT GETDATE(),
        [ThoiGianCheckOut] DATETIME NULL,
        [AnhCheckIn] NVARCHAR(MAX) NULL,
        [AnhCheckOut] NVARCHAR(MAX) NULL,
        [TrangThaiCheckIn] NVARCHAR(60) NOT NULL DEFAULT N'Đúng giờ',
        [SoPhutTre] INT NOT NULL DEFAULT 0,
        [TrangThaiCheckOut] NVARCHAR(60) NULL,
        [SoPhutLamThucTe] INT NOT NULL DEFAULT 0,
        [DonGiaGio] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [LuongCa] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [TienThuong] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [GhiChuQuanLy] NVARCHAR(300) NULL,
        [DoTuongDongCheckIn] FLOAT NULL,
        [DoTuongDongCheckOut] FLOAT NULL,
        [TrangThaiXacThucCheckIn] NVARCHAR(100) NULL,
        [TrangThaiXacThucCheckOut] NVARCHAR(100) NULL,
        CONSTRAINT [FK_CHAMCONG_NHANVIEN] FOREIGN KEY ([MaNV]) REFERENCES [dbo].[NHANVIEN]([MaNV])
    );
END;

IF OBJECT_ID(N'[dbo].[NHANVIEN_KHUONMAT]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[NHANVIEN_KHUONMAT](
        [MaNV] INT NOT NULL PRIMARY KEY,
        [FaceEmbedding] VARBINARY(4096) NOT NULL,
        [AnhKhuonMatMau] NVARCHAR(MAX) NOT NULL,
        [ModelVersion] NVARCHAR(60) NOT NULL DEFAULT N'ArcFace-LResNet100E-IR-int8-v2-DualWB',
        [SoAnhMau] INT NOT NULL DEFAULT 1,
        [NgayDangKy] DATETIME NOT NULL DEFAULT GETDATE(),
        [NguoiDangKyMaNV] INT NULL,
        CONSTRAINT [FK_NVKM_NHANVIEN] FOREIGN KEY ([MaNV]) REFERENCES [dbo].[NHANVIEN]([MaNV]) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'[dbo].[NHANVIEN_KHUONMAT_MAU]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[NHANVIEN_KHUONMAT_MAU](
        [MaMau] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [MaNV] INT NOT NULL,
        [FaceEmbedding] VARBINARY(4096) NOT NULL,
        [AnhMau] NVARCHAR(MAX) NOT NULL,
        [NguonAnh] NVARCHAR(30) NOT NULL DEFAULT N'Webcam',
        [GhiChuGoc] NVARCHAR(80) NULL,
        [DoTinCay] FLOAT NOT NULL DEFAULT 1.0,
        [ModelVersion] NVARCHAR(60) NOT NULL DEFAULT N'ArcFace-LResNet100E-IR-int8-v2-DualWB',
        [NgayTao] DATETIME NOT NULL DEFAULT GETDATE(),
        [NguoiTaoMaNV] INT NULL,
        CONSTRAINT [FK_NVKMM_NHANVIEN] FOREIGN KEY ([MaNV]) REFERENCES [dbo].[NHANVIEN]([MaNV]) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'[dbo].[KHACHHANG]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[KHACHHANG](
        [MaKH] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TenKH] NVARCHAR(100) NOT NULL,
        [SDT] NVARCHAR(20) NOT NULL UNIQUE,
        [DiemTichLuy] INT NOT NULL DEFAULT 0,
        [Email] NVARCHAR(120) NOT NULL UNIQUE,
        [MatKhau] NVARCHAR(255) NOT NULL,
        [HangThanhVien] NVARCHAR(50) NOT NULL DEFAULT N'Thành viên'
    );
END;

IF OBJECT_ID(N'[dbo].[DATBAN]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DATBAN](
        [MaDatBan] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [GioDat] NVARCHAR(20) NOT NULL,
        [NgayDat] DATETIME NOT NULL DEFAULT GETDATE(),
        [MaKH] INT NOT NULL,
        [MaBan] INT NOT NULL,
        CONSTRAINT [FK_DATBAN_KHACHHANG] FOREIGN KEY ([MaKH]) REFERENCES [dbo].[KHACHHANG]([MaKH]),
        CONSTRAINT [FK_DATBAN_BAN] FOREIGN KEY ([MaBan]) REFERENCES [dbo].[BAN]([MaBan])
    );
END;

IF OBJECT_ID(N'[dbo].[KHUYENMAI]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[KHUYENMAI](
        [MaKM] NVARCHAR(30) NOT NULL PRIMARY KEY,
        [TenKM] NVARCHAR(150) NOT NULL,
        [PhanTramGiam] INT NOT NULL,
        [DonToiThieu] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [SoLuongConLai] INT NOT NULL DEFAULT 0,
        [NgayBatDau] DATETIME NOT NULL,
        [NgayKetThuc] DATETIME NOT NULL
    );
END;

IF OBJECT_ID(N'[dbo].[HOADON]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[HOADON](
        [MaHD] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [NgayLap] DATETIME NOT NULL DEFAULT GETDATE(),
        [TongTien] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [MaNV] INT NULL,
        [MaKH] INT NULL,
        [MaBan] INT NULL,
        [LoaiDon] NVARCHAR(20) NOT NULL DEFAULT N'TaiQuan',
        [MaKM] NVARCHAR(30) NULL,
        [TienGiam] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [TrangThaiDon] NVARCHAR(30) NOT NULL DEFAULT N'ChoXacNhan',
        [PhuongThucTT] NVARCHAR(30) NULL,
        [MaGiaoDich] NVARCHAR(100) NULL,
        [ThoiGianDuKienPhut] INT NULL,
        [DaPhaCheXong] BIT NOT NULL DEFAULT 0,
        CONSTRAINT [FK_HOADON_BAN] FOREIGN KEY ([MaBan]) REFERENCES [dbo].[BAN]([MaBan]),
        CONSTRAINT [FK_HOADON_KHACHHANG] FOREIGN KEY ([MaKH]) REFERENCES [dbo].[KHACHHANG]([MaKH]),
        CONSTRAINT [FK_HOADON_NHANVIEN] FOREIGN KEY ([MaNV]) REFERENCES [dbo].[NHANVIEN]([MaNV]),
        CONSTRAINT [FK_HOADON_KHUYENMAI] FOREIGN KEY ([MaKM]) REFERENCES [dbo].[KHUYENMAI]([MaKM])
    );
END;

IF OBJECT_ID(N'[dbo].[CHITIETHOADON]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CHITIETHOADON](
        [MaCTHD] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [MaHD] INT NOT NULL,
        [MaMon] INT NOT NULL,
        [SoLuong] INT NOT NULL,
        [DonGia] DECIMAL(18,2) NOT NULL,
        [GiaTopping] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [GhiChu] NVARCHAR(500) NULL,
        CONSTRAINT [FK_CTHD_HOADON] FOREIGN KEY ([MaHD]) REFERENCES [dbo].[HOADON]([MaHD]) ON DELETE CASCADE,
        CONSTRAINT [FK_CTHD_MONAN] FOREIGN KEY ([MaMon]) REFERENCES [dbo].[MONAN]([MaMon])
    );
END;

IF OBJECT_ID(N'[dbo].[PHIEUKHO]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PHIEUKHO](
        [MaPhieu] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [NgayLap] DATETIME NOT NULL DEFAULT GETDATE(),
        [LoaiPhieu] NVARCHAR(20) NOT NULL,
        [SoLuong] DECIMAL(18,2) NOT NULL,
        [DonGiaNhap] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [ThanhTien] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [GhiChu] NVARCHAR(300) NULL,
        [MaNV] INT NOT NULL,
        [MaNL] INT NOT NULL,
        CONSTRAINT [FK_PHIEUKHO_NHANVIEN] FOREIGN KEY ([MaNV]) REFERENCES [dbo].[NHANVIEN]([MaNV]),
        CONSTRAINT [FK_PHIEUKHO_NGUYENLIEU] FOREIGN KEY ([MaNL]) REFERENCES [dbo].[NGUYENLIEU]([MaNL])
    );
END;

IF OBJECT_ID(N'[dbo].[YEUCAUHOTRO]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[YEUCAUHOTRO](
        [MaYC] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [NoiDungYeuCau] NVARCHAR(300) NOT NULL,
        [ThoiGianGui] DATETIME NOT NULL DEFAULT GETDATE(),
        [TrangThai] NVARCHAR(30) NOT NULL DEFAULT N'ChoXuLy',
        [MaBan] INT NOT NULL,
        CONSTRAINT [FK_YEUCAUHOTRO_BAN] FOREIGN KEY ([MaBan]) REFERENCES [dbo].[BAN]([MaBan])
    );
END;

IF OBJECT_ID(N'[dbo].[OTP_XACTHUC]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[OTP_XACTHUC](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [Email] NVARCHAR(120) NOT NULL,
        [MaOTP] NVARCHAR(10) NOT NULL,
        [LoaiOTP] NVARCHAR(30) NOT NULL,
        [ThoiGianHetHan] DATETIME NOT NULL,
        [DaSuDung] BIT NOT NULL DEFAULT 0
    );
END;

IF COL_LENGTH(N'dbo.HOADON', N'ThoiGianDuKienPhut') IS NULL
BEGIN
    ALTER TABLE [dbo].[HOADON] ADD [ThoiGianDuKienPhut] INT NULL;
END;

IF COL_LENGTH(N'dbo.HOADON', N'DaPhaCheXong') IS NULL
BEGIN
    ALTER TABLE [dbo].[HOADON] ADD [DaPhaCheXong] BIT NOT NULL CONSTRAINT [DF_HOADON_DaPhaCheXong] DEFAULT(0);
    EXEC(N'UPDATE [dbo].[HOADON] SET [DaPhaCheXong] = 1 WHERE [TrangThaiDon] IN (N''DaHoanThanh'', N''DaThanhToan'', N''DaHuy'')');
END;

IF COL_LENGTH(N'dbo.CHITIETHOADON', N'GhiChu') IS NOT NULL AND COL_LENGTH(N'dbo.CHITIETHOADON', N'GhiChu') < 1000
BEGIN
    ALTER TABLE [dbo].[CHITIETHOADON] ALTER COLUMN [GhiChu] NVARCHAR(500) NULL;
END;

IF COL_LENGTH(N'dbo.YEUCAUHOTRO', N'NoiDungYeuCau') IS NOT NULL AND COL_LENGTH(N'dbo.YEUCAUHOTRO', N'NoiDungYeuCau') < 1000
BEGIN
    ALTER TABLE [dbo].[YEUCAUHOTRO] ALTER COLUMN [NoiDungYeuCau] NVARCHAR(500) NOT NULL;
END;

IF COL_LENGTH(N'dbo.NHANVIEN', N'CaLamViec') IS NOT NULL AND COL_LENGTH(N'dbo.NHANVIEN', N'CaLamViec') < 100
BEGIN
    ALTER TABLE [dbo].[NHANVIEN] ALTER COLUMN [CaLamViec] NVARCHAR(50) NULL;
END;

IF COL_LENGTH(N'dbo.NHANVIEN', N'LuongTheoCa') IS NULL
BEGIN
    ALTER TABLE [dbo].[NHANVIEN] ADD [LuongTheoCa] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_NHANVIEN_LuongTheoCa] DEFAULT(200000);
    EXEC(N'UPDATE [dbo].[NHANVIEN] SET [LuongTheoCa] = CASE [RoleID] WHEN 1 THEN 350000 WHEN 3 THEN 220000 ELSE 200000 END');
END;

IF COL_LENGTH(N'dbo.HOADON', N'MaGiaoDich') IS NOT NULL AND COL_LENGTH(N'dbo.HOADON', N'MaGiaoDich') < 200
BEGIN
    ALTER TABLE [dbo].[HOADON] ALTER COLUMN [MaGiaoDich] NVARCHAR(100) NULL;
END;

IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.HOADON') AND name = N'MaBan' AND is_nullable = 0)
BEGIN
    ALTER TABLE [dbo].[HOADON] ALTER COLUMN [MaBan] INT NULL;
END;

IF COL_LENGTH(N'dbo.HOADON', N'LoaiDon') IS NULL
BEGIN
    ALTER TABLE [dbo].[HOADON] ADD [LoaiDon] NVARCHAR(20) NOT NULL CONSTRAINT [DF_HOADON_LoaiDon] DEFAULT(N'TaiQuan');
END;

IF COL_LENGTH(N'dbo.NHANVIEN', N'LuongTheoGio') IS NULL
BEGIN
    ALTER TABLE [dbo].[NHANVIEN] ADD [LuongTheoGio] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_NHANVIEN_LuongTheoGio] DEFAULT(30000);
    EXEC(N'UPDATE [dbo].[NHANVIEN] SET [LuongTheoGio] = CASE [RoleID] WHEN 1 THEN 45000 WHEN 3 THEN 35000 ELSE 30000 END');
END;

EXEC(N'UPDATE [dbo].[NHANVIEN] SET [CaLamViec] = N''Full-time 1'' WHERE [CaLamViec] = N''Full-time''');

IF COL_LENGTH(N'dbo.CHAMCONG_CA', N'SoPhutLamThucTe') IS NULL
BEGIN
    ALTER TABLE [dbo].[CHAMCONG_CA] ADD [SoPhutLamThucTe] INT NOT NULL CONSTRAINT [DF_CHAMCONG_CA_SoPhutLamThucTe] DEFAULT(0);
    EXEC(N'UPDATE [dbo].[CHAMCONG_CA] SET [SoPhutLamThucTe] = CASE WHEN [ThoiGianCheckOut] IS NOT NULL AND [ThoiGianCheckOut] > [ThoiGianCheckIn] THEN DATEDIFF(MINUTE, [ThoiGianCheckIn], [ThoiGianCheckOut]) ELSE 0 END');
END;

IF COL_LENGTH(N'dbo.CHAMCONG_CA', N'DonGiaGio') IS NULL
BEGIN
    ALTER TABLE [dbo].[CHAMCONG_CA] ADD [DonGiaGio] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_CHAMCONG_CA_DonGiaGio] DEFAULT(0);
    EXEC(N'UPDATE c SET c.[DonGiaGio] = nv.[LuongTheoGio] FROM [dbo].[CHAMCONG_CA] c JOIN [dbo].[NHANVIEN] nv ON c.[MaNV] = nv.[MaNV]');
END;

IF COL_LENGTH(N'dbo.CHAMCONG_CA', N'DoTuongDongCheckIn') IS NULL
BEGIN
    ALTER TABLE [dbo].[CHAMCONG_CA] ADD [DoTuongDongCheckIn] FLOAT NULL;
END;

IF COL_LENGTH(N'dbo.CHAMCONG_CA', N'DoTuongDongCheckOut') IS NULL
BEGIN
    ALTER TABLE [dbo].[CHAMCONG_CA] ADD [DoTuongDongCheckOut] FLOAT NULL;
END;

IF COL_LENGTH(N'dbo.CHAMCONG_CA', N'TrangThaiXacThucCheckIn') IS NULL
BEGIN
    ALTER TABLE [dbo].[CHAMCONG_CA] ADD [TrangThaiXacThucCheckIn] NVARCHAR(100) NULL;
END;

IF COL_LENGTH(N'dbo.CHAMCONG_CA', N'TrangThaiXacThucCheckOut') IS NULL
BEGIN
    ALTER TABLE [dbo].[CHAMCONG_CA] ADD [TrangThaiXacThucCheckOut] NVARCHAR(100) NULL;
END;

IF COL_LENGTH(N'dbo.NHANVIEN_KHUONMAT', N'SoAnhMau') IS NULL
BEGIN
    ALTER TABLE [dbo].[NHANVIEN_KHUONMAT] ADD [SoAnhMau] INT NOT NULL CONSTRAINT [DF_NHANVIEN_KHUONMAT_SoAnhMau] DEFAULT(1);
END;

-- Tự động đồng bộ các bản ghi khuôn mặt cũ từ NHANVIEN_KHUONMAT sang NHANVIEN_KHUONMAT_MAU (nếu chưa có)
INSERT INTO [dbo].[NHANVIEN_KHUONMAT_MAU] ([MaNV], [FaceEmbedding], [AnhMau], [NguonAnh], [GhiChuGoc], [DoTinCay], [ModelVersion], [NgayTao], [NguoiTaoMaNV])
SELECT f.[MaNV], f.[FaceEmbedding], f.[AnhKhuonMatMau], N'Webcam', N'Khuôn mặt gốc', 1.0, f.[ModelVersion], f.[NgayDangKy], f.[NguoiDangKyMaNV]
FROM [dbo].[NHANVIEN_KHUONMAT] f
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[NHANVIEN_KHUONMAT_MAU] m WHERE m.[MaNV] = f.[MaNV]);

IF OBJECT_ID(N'[dbo].[THONGBAO]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[THONGBAO](
        [MaTB] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [TargetScope] NVARCHAR(30) NOT NULL,
        [TargetUserId] INT NULL,
        [Title] NVARCHAR(160) NOT NULL,
        [Message] NVARCHAR(500) NOT NULL,
        [Kind] NVARCHAR(20) NOT NULL DEFAULT N'Info',
        [TargetTab] NVARCHAR(40) NULL,
        [CreatedAt] DATETIME NOT NULL DEFAULT GETDATE()
    );
END;

IF OBJECT_ID(N'[dbo].[THONGBAO_TRANGTHAI_USER]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[THONGBAO_TRANGTHAI_USER](
        [UserType] NVARCHAR(20) NOT NULL,
        [UserId] INT NOT NULL,
        [LastReadId] INT NOT NULL DEFAULT 0,
        [ClearedBeforeId] INT NOT NULL DEFAULT 0,
        CONSTRAINT [PK_THONGBAO_TRANGTHAI_USER] PRIMARY KEY CLUSTERED ([UserType] ASC, [UserId] ASC)
    );
END;

IF OBJECT_ID(N'[dbo].[THONGBAO_DADOC]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[THONGBAO_DADOC](
        [UserType] NVARCHAR(20) NOT NULL,
        [UserId] INT NOT NULL,
        [MaTB] INT NOT NULL,
        CONSTRAINT [PK_THONGBAO_DADOC] PRIMARY KEY CLUSTERED ([UserType] ASC, [UserId] ASC, [MaTB] ASC)
    );
END;

-- Chuẩn hóa TargetScope cũ từng lưu nhầm tên SignalR Group sang scope chuẩn của NotificationsController
UPDATE [dbo].[THONGBAO] SET [TargetScope] = N'QuanLy' WHERE [TargetScope] = N'Group_QuanLy';
UPDATE [dbo].[THONGBAO] SET [TargetScope] = N'KDS' WHERE [TargetScope] = N'Group_KDS';
UPDATE [dbo].[THONGBAO] SET [TargetScope] = N'Customer' WHERE [TargetScope] = N'Group_KhachHang';

IF OBJECT_ID(N'[dbo].[PHIEN_THANHTOAN_QR]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PHIEN_THANHTOAN_QR](
        [TxnRef] NVARCHAR(64) NOT NULL PRIMARY KEY,
        [Provider] NVARCHAR(20) NOT NULL DEFAULT N'SePay',
        [MaBan] INT NULL,
        [TargetOrderId] INT NULL,
        [MaNV] INT NULL,
        [CreatedByCustomerId] INT NULL,
        [MaKM] NVARCHAR(30) NULL,
        [DiemSuDung] INT NOT NULL DEFAULT 0,
        [ExpectedAmount] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [OrderIdsJson] NVARCHAR(MAX) NULL,
        [SplitItemsJson] NVARCHAR(MAX) NULL,
        [Status] NVARCHAR(20) NOT NULL DEFAULT N'Pending',
        [RetryCount] INT NOT NULL DEFAULT 0,
        [LastError] NVARCHAR(500) NULL,
        [ReceiptJson] NVARCHAR(MAX) NULL,
        [CreatedAt] DATETIME NOT NULL DEFAULT GETDATE(),
        [UpdatedAt] DATETIME NOT NULL DEFAULT GETDATE()
    );
END;

IF OBJECT_ID(N'[dbo].[GIAOCA_DOISOAT]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[GIAOCA_DOISOAT](
        [MaGiaoCa] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [MaChamCong] INT NULL,
        [MaNV] INT NOT NULL,
        [TenCa] NVARCHAR(50) NOT NULL DEFAULT N'Ca Sáng',
        [ThoiGianMo] DATETIME NOT NULL DEFAULT GETDATE(),
        [ThoiGianDong] DATETIME NULL,
        [QuyDauCa] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [DoanhThuTienMat] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [DoanhThuVietQR] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [DoanhThuVnPay] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [TongDoanhThu] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [TongGiamGia] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [SoDonDaThanhToan] INT NOT NULL DEFAULT 0,
        [SoDonHuy] INT NOT NULL DEFAULT 0,
        [TienMatKyVong] DECIMAL(18,2) NOT NULL DEFAULT 0,
        [TienMatThucTe] DECIMAL(18,2) NULL,
        [ChenhLech] DECIMAL(18,2) NULL,
        [TrangThai] NVARCHAR(20) NOT NULL DEFAULT N'DangMo',
        [GhiChu] NVARCHAR(500) NULL,
        [NguoiNhanCa] NVARCHAR(100) NULL,
        CONSTRAINT [FK_GIAOCA_NHANVIEN] FOREIGN KEY ([MaNV]) REFERENCES [dbo].[NHANVIEN]([MaNV]),
        CONSTRAINT [FK_GIAOCA_CHAMCONG] FOREIGN KEY ([MaChamCong]) REFERENCES [dbo].[CHAMCONG_CA]([MaChamCong]) ON DELETE SET NULL
    );
END;

IF COL_LENGTH(N'dbo.NGUYENLIEU', N'NhaCungCap') IS NULL
BEGIN
    ALTER TABLE [dbo].[NGUYENLIEU] ADD [NhaCungCap] NVARCHAR(120) NULL;
END;

IF COL_LENGTH(N'dbo.NGUYENLIEU', N'DonGiaNhap') IS NULL
BEGIN
    ALTER TABLE [dbo].[NGUYENLIEU] ADD [DonGiaNhap] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_NGUYENLIEU_DonGiaNhap] DEFAULT(0);
END;

IF COL_LENGTH(N'dbo.PHIEUKHO', N'DonGiaNhap') IS NULL
BEGIN
    ALTER TABLE [dbo].[PHIEUKHO] ADD [DonGiaNhap] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_PHIEUKHO_DonGiaNhap] DEFAULT(0);
END;

IF COL_LENGTH(N'dbo.PHIEUKHO', N'ThanhTien') IS NULL
BEGIN
    ALTER TABLE [dbo].[PHIEUKHO] ADD [ThanhTien] DECIMAL(18,2) NOT NULL CONSTRAINT [DF_PHIEUKHO_ThanhTien] DEFAULT(0);
END;";

            await db.Database.ExecuteSqlRawAsync(ddl);

            const string indexDdl = @"
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_CHAMCONG_CA_MaNV_NgayLam_TenCa' AND object_id = OBJECT_ID(N'[dbo].[CHAMCONG_CA]'))
BEGIN
    ;WITH Dedup AS (
        SELECT [MaChamCong],
               ROW_NUMBER() OVER (
                   PARTITION BY [MaNV], [NgayLam], [TenCa]
                   ORDER BY CASE WHEN [ThoiGianCheckOut] IS NOT NULL THEN 0 ELSE 1 END, [MaChamCong] ASC
               ) AS rn
        FROM [dbo].[CHAMCONG_CA]
    )
    DELETE FROM Dedup WHERE rn > 1;

    EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [UX_CHAMCONG_CA_MaNV_NgayLam_TenCa] ON [dbo].[CHAMCONG_CA] ([MaNV] ASC, [NgayLam] ASC, [TenCa] ASC)');
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CHAMCONG_CA_MaNV_Open' AND object_id = OBJECT_ID(N'[dbo].[CHAMCONG_CA]'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX [IX_CHAMCONG_CA_MaNV_Open] ON [dbo].[CHAMCONG_CA] ([MaNV] ASC) INCLUDE ([NgayLam], [TenCa], [ThoiGianCheckIn]) WHERE [ThoiGianCheckOut] IS NULL');
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CHAMCONG_CA_NgayLam_MaNV' AND object_id = OBJECT_ID(N'[dbo].[CHAMCONG_CA]'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX [IX_CHAMCONG_CA_NgayLam_MaNV] ON [dbo].[CHAMCONG_CA] ([NgayLam] ASC, [MaNV] ASC) INCLUDE ([TenCa], [GioBatDauCa], [GioKetThucCa], [ThoiGianCheckIn], [ThoiGianCheckOut], [TrangThaiCheckIn], [SoPhutTre], [TrangThaiCheckOut], [SoPhutLamThucTe], [DonGiaGio], [LuongCa], [TienThuong], [GhiChuQuanLy])');
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_THONGBAO_Scope_User_CreatedAt' AND object_id = OBJECT_ID(N'[dbo].[THONGBAO]'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX [IX_THONGBAO_Scope_User_CreatedAt] ON [dbo].[THONGBAO] ([TargetScope] ASC, [TargetUserId] ASC, [CreatedAt] DESC) INCLUDE ([Title], [Message], [Kind], [TargetTab])');
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_NVKMM_MaNV' AND object_id = OBJECT_ID(N'[dbo].[NHANVIEN_KHUONMAT_MAU]'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX [IX_NVKMM_MaNV] ON [dbo].[NHANVIEN_KHUONMAT_MAU] ([MaNV] ASC, [NgayTao] ASC)');
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PHIEN_QR_Status_CreatedAt' AND object_id = OBJECT_ID(N'[dbo].[PHIEN_THANHTOAN_QR]'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX [IX_PHIEN_QR_Status_CreatedAt] ON [dbo].[PHIEN_THANHTOAN_QR] ([Status] ASC, [CreatedAt] DESC)');
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_GIAOCA_DOISOAT_TrangThai_ThoiGianMo' AND object_id = OBJECT_ID(N'[dbo].[GIAOCA_DOISOAT]'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX [IX_GIAOCA_DOISOAT_TrangThai_ThoiGianMo] ON [dbo].[GIAOCA_DOISOAT] ([TrangThai] ASC, [ThoiGianMo] DESC)');
END;";

            await db.Database.OpenConnectionAsync();
            try
            {
                await db.Database.ExecuteSqlRawAsync("SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;");
                await db.Database.ExecuteSqlRawAsync(indexDdl);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }

        private static async Task SeedDataAsync(CafeDbContext db)
        {
            string defaultPassHash = PasswordHelper.HashPassword("123456");

            // 1. Bàn (10 bàn)
            if (!await db.Bans.AnyAsync())
            {
                for (int i = 1; i <= 10; i++)
                {
                    db.Bans.Add(new Ban { TenBan = $"Bàn {i:D2}", TrangThai = TableStatus.Trong });
                }
                await db.SaveChangesAsync();
            }

            // 2. Nhân viên mặc định
            if (!await db.NhanViens.AnyAsync())
            {
                db.NhanViens.AddRange(
                    new NhanVien { HoTen = "Nguyễn Văn Quản Lý", SDT = "0901000001", ChucVu = "Quản lý", RoleID = 1, Username = "admin", Password = defaultPassHash, CaLamViec = "Full-time 1", LuongTheoCa = 360000m, LuongTheoGio = 45000m, TrangThai = true },
                    new NhanVien { HoTen = "Trần Thị Thu Ngân", SDT = "0901000002", ChucVu = "Thu ngân", RoleID = 2, Username = "thungan", Password = defaultPassHash, CaLamViec = "Ca Sáng", LuongTheoCa = 120000m, LuongTheoGio = 30000m, TrangThai = true },
                    new NhanVien { HoTen = "Lê Văn Pha Chế", SDT = "0901000003", ChucVu = "Pha chế", RoleID = 3, Username = "barista", Password = defaultPassHash, CaLamViec = "Ca Sáng", LuongTheoCa = 140000m, LuongTheoGio = 35000m, TrangThai = true }
                );
                await db.SaveChangesAsync();
            }

            // 3. Khách hàng mẫu
            if (!await db.KhachHangs.AnyAsync())
            {
                db.KhachHangs.AddRange(
                    new KhachHang { TenKH = "Nguyễn Minh Anh", SDT = "0912345678", Email = "minhanh@uit.edu.vn", MatKhau = defaultPassHash, DiemTichLuy = 120, HangThanhVien = "Vàng" },
                    new KhachHang { TenKH = "Trần Quốc Bảo", SDT = "0987654321", Email = "quocbao@uit.edu.vn", MatKhau = defaultPassHash, DiemTichLuy = 30, HangThanhVien = "Thành viên" }
                );
                await db.SaveChangesAsync();
            }

            // 4. Khuyến mãi mẫu
            if (!await db.KhuyenMais.AnyAsync())
            {
                db.KhuyenMais.AddRange(
                    new KhuyenMai { MaKM = "WELCOME10", TenKM = "Giảm 10% chào bạn mới", PhanTramGiam = 10, DonToiThieu = 30000m, SoLuongConLai = 100, NgayBatDau = DateTime.Today.AddDays(-7), NgayKetThuc = DateTime.Today.AddYears(1) },
                    new KhuyenMai { MaKM = "VIP20", TenKM = "Giảm 20% đơn từ 100k", PhanTramGiam = 20, DonToiThieu = 100000m, SoLuongConLai = 50, NgayBatDau = DateTime.Today.AddDays(-7), NgayKetThuc = DateTime.Today.AddYears(1) }
                );
                await db.SaveChangesAsync();
            }

            // 5. Danh mục món (5 nhóm)
            var requiredCategories = new[] { "Cà phê", "Trà sữa", "Trà trái cây", "Bánh ngọt", "Đá xay (Freeze)" };
            var existingCategories = await db.DanhMucMons.ToListAsync();
            foreach (var catName in requiredCategories)
            {
                if (!existingCategories.Any(c => c.TenDM == catName))
                {
                    var cat = new DanhMucMon { TenDM = catName };
                    db.DanhMucMons.Add(cat);
                    existingCategories.Add(cat);
                }
            }
            await db.SaveChangesAsync();
            var catMap = (await db.DanhMucMons.ToListAsync()).ToDictionary(c => c.TenDM, c => c.MaDM);

            // 6. Nguyên liệu (25 loại)
            if (!await db.NguyenLieus.AnyAsync())
            {
                db.NguyenLieus.AddRange(
                    new NguyenLieu { TenNL = "Bột cà phê Robusta", DonViTinh = "g", SoLuongTon = 5000, MucToiThieu = 500 },
                    new NguyenLieu { TenNL = "Sữa đặc", DonViTinh = "ml", SoLuongTon = 4000, MucToiThieu = 400 },
                    new NguyenLieu { TenNL = "Sữa tươi không đường", DonViTinh = "ml", SoLuongTon = 8000, MucToiThieu = 1000 },
                    new NguyenLieu { TenNL = "Trà đen", DonViTinh = "g", SoLuongTon = 2000, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Đường nước", DonViTinh = "ml", SoLuongTon = 5000, MucToiThieu = 500 },
                    new NguyenLieu { TenNL = "Trân châu đen", DonViTinh = "g", SoLuongTon = 2000, MucToiThieu = 300 },
                    new NguyenLieu { TenNL = "Thạch dừa", DonViTinh = "g", SoLuongTon = 2000, MucToiThieu = 300 },
                    new NguyenLieu { TenNL = "Bánh Tiramisu", DonViTinh = "cái", SoLuongTon = 25, MucToiThieu = 5 },
                    new NguyenLieu { TenNL = "Bột Matcha Nhật", DonViTinh = "g", SoLuongTon = 800, MucToiThieu = 150 },
                    new NguyenLieu { TenNL = "Bột Cacao / Sô-cô-la", DonViTinh = "g", SoLuongTon = 1000, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Trà Ô Long", DonViTinh = "g", SoLuongTon = 1000, MucToiThieu = 150 },
                    new NguyenLieu { TenNL = "Kem béo Rich / Whipping", DonViTinh = "ml", SoLuongTon = 2500, MucToiThieu = 400 },
                    new NguyenLieu { TenNL = "Bột phô mai (Cheese Foam)", DonViTinh = "g", SoLuongTon = 800, MucToiThieu = 150 },
                    new NguyenLieu { TenNL = "Sốt Caramel", DonViTinh = "ml", SoLuongTon = 1200, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Sốt Sô-cô-la", DonViTinh = "ml", SoLuongTon = 1200, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Sữa yến mạch (Oat Milk)", DonViTinh = "ml", SoLuongTon = 2000, MucToiThieu = 300 },
                    new NguyenLieu { TenNL = "Trân châu trắng 3Q", DonViTinh = "g", SoLuongTon = 1200, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Pudding trứng", DonViTinh = "phần", SoLuongTon = 60, MucToiThieu = 10 },
                    new NguyenLieu { TenNL = "Củ năng giòn", DonViTinh = "g", SoLuongTon = 1000, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Thạch đào / Nha đam", DonViTinh = "g", SoLuongTon = 1000, MucToiThieu = 200 },
                    new NguyenLieu { TenNL = "Bánh Oreo nghiền", DonViTinh = "g", SoLuongTon = 800, MucToiThieu = 150 },
                    new NguyenLieu { TenNL = "Siro Đào / Vải / Dâu", DonViTinh = "ml", SoLuongTon = 2000, MucToiThieu = 300 },
                    new NguyenLieu { TenNL = "Bánh Croissant Bơ Pháp", DonViTinh = "cái", SoLuongTon = 25, MucToiThieu = 5 },
                    new NguyenLieu { TenNL = "Bánh Mousse Chanh Dây", DonViTinh = "cái", SoLuongTon = 20, MucToiThieu = 5 },
                    new NguyenLieu { TenNL = "Bánh Phô Mai Cháy", DonViTinh = "cái", SoLuongTon = 20, MucToiThieu = 5 }
                );
                await db.SaveChangesAsync();
            }

            // 6b. Tự động cập nhật đơn giá nhập (VNĐ/ĐVT) & Nhà cung cấp mặc định cho 25 nguyên liệu (idempotent — không ghi đè giá Admin đã tùy chỉnh)
            var defaultCostCatalog = new Dictionary<string, (decimal UnitCost, string Supplier)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Bột cà phê Robusta"] = (240m, "Cà phê Cầu Đất Farm"),
                ["Sữa đặc"] = (62m, "Vinamilk Distribution"),
                ["Sữa tươi không đường"] = (34m, "Dalatmilk / TH True Milk"),
                ["Trà đen"] = (220m, "Trà Lộc Phát Bảo Lộc"),
                ["Đường nước"] = (28m, "Đường Biên Hòa"),
                ["Trân châu đen"] = (65m, "Nguyên liệu Pha chế Việt"),
                ["Thạch dừa"] = (50m, "Nguyên liệu Pha chế Việt"),
                ["Bánh Tiramisu"] = (19000m, "Tiệm Bánh Thủ Công UIT Bakery"),
                ["Bột Matcha Nhật"] = (1400m, "Uji Matcha Import"),
                ["Bột Cacao / Sô-cô-la"] = (280m, "Cacao Đắk Lắk"),
                ["Trà Ô Long"] = (320m, "Trà Ô Long Bảo Lộc"),
                ["Kem béo Rich / Whipping"] = (115m, "Rich's Vietnam"),
                ["Bột phô mai (Cheese Foam)"] = (340m, "Nguyên liệu Pha chế Việt"),
                ["Sốt Caramel"] = (140m, "Torani / Monin Vietnam"),
                ["Sốt Sô-cô-la"] = (135m, "Torani / Monin Vietnam"),
                ["Sữa yến mạch (Oat Milk)"] = (68m, "Oatside Vietnam"),
                ["Trân châu trắng 3Q"] = (85m, "Nguyên liệu Pha chế Việt"),
                ["Pudding trứng"] = (4500m, "Bếp nội bộ The UIT Coffee"),
                ["Củ năng giòn"] = (110m, "Nông sản Miền Tây"),
                ["Thạch đào / Nha đam"] = (60m, "Nguyên liệu Pha chế Việt"),
                ["Bánh Oreo nghiền"] = (150m, "Mondelez Kinh Đô"),
                ["Siro Đào / Vải / Dâu"] = (165m, "Monin Vietnam"),
                ["Bánh Croissant Bơ Pháp"] = (15000m, "Tiệm Bánh Thủ Công UIT Bakery"),
                ["Bánh Mousse Chanh Dây"] = (21000m, "Tiệm Bánh Thủ Công UIT Bakery"),
                ["Bánh Phô Mai Cháy"] = (24000m, "Tiệm Bánh Thủ Công UIT Bakery")
            };

            var existingIngredients = await db.NguyenLieus.ToListAsync();
            bool anyCostSeeded = false;
            foreach (var nl in existingIngredients)
            {
                if (defaultCostCatalog.TryGetValue(nl.TenNL, out var info))
                {
                    if (nl.DonGiaNhap <= 0m)
                    {
                        nl.DonGiaNhap = info.UnitCost;
                        anyCostSeeded = true;
                    }
                    if (string.IsNullOrWhiteSpace(nl.NhaCungCap))
                    {
                        nl.NhaCungCap = info.Supplier;
                        anyCostSeeded = true;
                    }
                }
            }
            if (anyCostSeeded)
                await db.SaveChangesAsync();

            // 7. Thực đơn (27 món chuẩn quán cafe Việt Nam)
            if (!await db.MonAns.AnyAsync())
            {
                db.MonAns.AddRange(
                    // Cà phê
                    new MonAn { TenMon = "Cà phê đen đá", DonGia = 25000, MaDM = catMap["Cà phê"], HinhAnh = "capheden.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Cà phê sữa đá", DonGia = 29000, MaDM = catMap["Cà phê"], HinhAnh = "caphesua.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Bạc xỉu đá", DonGia = 32000, MaDM = catMap["Cà phê"], HinhAnh = "bacxiu.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Cà phê muối", DonGia = 35000, MaDM = catMap["Cà phê"], HinhAnh = "caphemuoi.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Americano đá", DonGia = 35000, MaDM = catMap["Cà phê"], HinhAnh = "americano.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Latte nghệ thuật", DonGia = 45000, MaDM = catMap["Cà phê"], HinhAnh = "latte.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Cappuccino Ý", DonGia = 45000, MaDM = catMap["Cà phê"], HinhAnh = "cappuccino.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Caramel Macchiato", DonGia = 49000, MaDM = catMap["Cà phê"], HinhAnh = "caramel_macchiato.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Cold Brew Cam Sả", DonGia = 45000, MaDM = catMap["Cà phê"], HinhAnh = "coldbrew_camsa.jpg", TrangThai = "ConHang" },
                    // Trà sữa
                    new MonAn { TenMon = "Trà sữa truyền thống", DonGia = 38000, MaDM = catMap["Trà sữa"], HinhAnh = "trasua.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Trà sữa Ô Long nướng", DonGia = 42000, MaDM = catMap["Trà sữa"], HinhAnh = "trasua_olong.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Trà sữa Matcha Nhật", DonGia = 45000, MaDM = catMap["Trà sữa"], HinhAnh = "trasua_matcha.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Sữa tươi trân châu đường đen", DonGia = 45000, MaDM = catMap["Trà sữa"], HinhAnh = "suatuoi_tcd.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Hồng trà sữa Kem Cheese", DonGia = 45000, MaDM = catMap["Trà sữa"], HinhAnh = "hongtra_cheese.jpg", TrangThai = "ConHang" },
                    // Trà trái cây
                    new MonAn { TenMon = "Trà đào cam sả", DonGia = 42000, MaDM = catMap["Trà trái cây"], HinhAnh = "tradao.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Trà sen vàng củ năng", DonGia = 45000, MaDM = catMap["Trà trái cây"], HinhAnh = "trasenvang.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Trà vải hoa hồng", DonGia = 42000, MaDM = catMap["Trà trái cây"], HinhAnh = "travai.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Trà dâu tằm pha lê tuyết", DonGia = 45000, MaDM = catMap["Trà trái cây"], HinhAnh = "tradautam.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Trà ổi hồng hạt chia", DonGia = 42000, MaDM = catMap["Trà trái cây"], HinhAnh = "traoihong.jpg", TrangThai = "ConHang" },
                    // Đá xay (Freeze)
                    new MonAn { TenMon = "Freeze Trà Xanh Matcha", DonGia = 55000, MaDM = catMap["Đá xay (Freeze)"], HinhAnh = "freeze_matcha.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Freeze Sô-cô-la Đá Xay", DonGia = 55000, MaDM = catMap["Đá xay (Freeze)"], HinhAnh = "freeze_choco.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Cookies & Cream Đá Xay", DonGia = 55000, MaDM = catMap["Đá xay (Freeze)"], HinhAnh = "cookies_cream.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Caramel Phin Freeze", DonGia = 52000, MaDM = catMap["Đá xay (Freeze)"], HinhAnh = "caramel_freeze.jpg", TrangThai = "ConHang" },
                    // Bánh ngọt
                    new MonAn { TenMon = "Bánh Tiramisu", DonGia = 39000, MaDM = catMap["Bánh ngọt"], HinhAnh = "tiramisu.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Bánh Croissant Bơ Pháp", DonGia = 32000, MaDM = catMap["Bánh ngọt"], HinhAnh = "croissant.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Bánh Mousse Chanh Dây", DonGia = 42000, MaDM = catMap["Bánh ngọt"], HinhAnh = "mousse_chanhday.jpg", TrangThai = "ConHang" },
                    new MonAn { TenMon = "Bánh Phô Mai Cháy (Basque)", DonGia = 48000, MaDM = catMap["Bánh ngọt"], HinhAnh = "basque_cheesecake.jpg", TrangThai = "ConHang" }
                );
                await db.SaveChangesAsync();
            }

            // 8. Topping (15 loại)
            if (!await db.Toppings.AnyAsync())
            {
                db.Toppings.AddRange(
                    new Topping { TenTopping = "Thêm Shot Espresso", DonGia = 10000 },
                    new Topping { TenTopping = "Trân châu đen", DonGia = 8000 },
                    new Topping { TenTopping = "Thạch dừa", DonGia = 7000 },
                    new Topping { TenTopping = "Kem muối (Salted Cream)", DonGia = 10000 },
                    new Topping { TenTopping = "Kem trứng nướng (Brûlée)", DonGia = 12000 },
                    new Topping { TenTopping = "Sốt Caramel", DonGia = 8000 },
                    new Topping { TenTopping = "Đổi Sữa yến mạch (Oat Milk)", DonGia = 12000 },
                    new Topping { TenTopping = "Trân châu trắng 3Q", DonGia = 8000 },
                    new Topping { TenTopping = "Kem phô mai (Cheese Foam)", DonGia = 10000 },
                    new Topping { TenTopping = "Pudding trứng", DonGia = 10000 },
                    new Topping { TenTopping = "Củ năng giòn", DonGia = 10000 },
                    new Topping { TenTopping = "Thạch đào / Nha đam", DonGia = 8000 },
                    new Topping { TenTopping = "Kem tươi (Whipping Cream)", DonGia = 10000 },
                    new Topping { TenTopping = "Bánh Oreo nghiền", DonGia = 8000 },
                    new Topping { TenTopping = "Sốt Sô-cô-la", DonGia = 8000 }
                );
                await db.SaveChangesAsync();
            }

            // 9. Liên kết DANHMUC_TOPPING (chỉ hiển thị topping phù hợp từng nhóm)
            if (!await db.DanhMucToppings.AnyAsync())
            {
                var topMap = (await db.Toppings.ToListAsync()).ToDictionary(t => t.TenTopping, t => t.MaTopping);
                var links = new (string Cat, string Top)[]
                {
                    ("Cà phê", "Thêm Shot Espresso"),
                    ("Cà phê", "Kem muối (Salted Cream)"),
                    ("Cà phê", "Kem trứng nướng (Brûlée)"),
                    ("Cà phê", "Sốt Caramel"),
                    ("Cà phê", "Đổi Sữa yến mạch (Oat Milk)"),
                    ("Trà sữa", "Trân châu đen"),
                    ("Trà sữa", "Trân châu trắng 3Q"),
                    ("Trà sữa", "Thạch dừa"),
                    ("Trà sữa", "Pudding trứng"),
                    ("Trà sữa", "Kem phô mai (Cheese Foam)"),
                    ("Trà sữa", "Kem trứng nướng (Brûlée)"),
                    ("Trà sữa", "Đổi Sữa yến mạch (Oat Milk)"),
                    ("Trà trái cây", "Trân châu trắng 3Q"),
                    ("Trà trái cây", "Thạch dừa"),
                    ("Trà trái cây", "Củ năng giòn"),
                    ("Trà trái cây", "Thạch đào / Nha đam"),
                    ("Trà trái cây", "Kem phô mai (Cheese Foam)"),
                    ("Đá xay (Freeze)", "Kem tươi (Whipping Cream)"),
                    ("Đá xay (Freeze)", "Sốt Caramel"),
                    ("Đá xay (Freeze)", "Sốt Sô-cô-la"),
                    ("Đá xay (Freeze)", "Bánh Oreo nghiền"),
                    ("Đá xay (Freeze)", "Thêm Shot Espresso"),
                    ("Bánh ngọt", "Kem tươi (Whipping Cream)"),
                    ("Bánh ngọt", "Sốt Caramel"),
                    ("Bánh ngọt", "Sốt Sô-cô-la")
                };

                foreach (var (cat, top) in links)
                {
                    if (catMap.TryGetValue(cat, out int dmId) && topMap.TryGetValue(top, out int topId))
                    {
                        db.DanhMucToppings.Add(new DanhMucTopping { MaDM = dmId, MaTopping = topId });
                    }
                }
                await db.SaveChangesAsync();
            }

            // 10. Công thức định lượng món (để tự động trừ kho khi duyệt đơn)
            if (!await db.CongThucDinhLuongs.AnyAsync())
            {
                var monMap = (await db.MonAns.ToListAsync()).ToDictionary(m => m.TenMon, m => m.MaMon);
                var ingMap = (await db.NguyenLieus.ToListAsync()).ToDictionary(n => n.TenNL, n => n.MaNL);

                var recipes = new (string Mon, string NL, decimal Qty)[]
                {
                    ("Cà phê đen đá", "Bột cà phê Robusta", 25), ("Cà phê đen đá", "Đường nước", 15),
                    ("Cà phê sữa đá", "Bột cà phê Robusta", 25), ("Cà phê sữa đá", "Sữa đặc", 35),
                    ("Bạc xỉu đá", "Bột cà phê Robusta", 15), ("Bạc xỉu đá", "Sữa đặc", 30), ("Bạc xỉu đá", "Sữa tươi không đường", 100),
                    ("Cà phê muối", "Bột cà phê Robusta", 20), ("Cà phê muối", "Sữa đặc", 25), ("Cà phê muối", "Kem béo Rich / Whipping", 35),
                    ("Americano đá", "Bột cà phê Robusta", 20), ("Americano đá", "Đường nước", 10),
                    ("Latte nghệ thuật", "Bột cà phê Robusta", 18), ("Latte nghệ thuật", "Sữa tươi không đường", 140),
                    ("Cappuccino Ý", "Bột cà phê Robusta", 18), ("Cappuccino Ý", "Sữa tươi không đường", 120),
                    ("Caramel Macchiato", "Bột cà phê Robusta", 18), ("Caramel Macchiato", "Sữa tươi không đường", 120), ("Caramel Macchiato", "Sốt Caramel", 20),
                    ("Cold Brew Cam Sả", "Bột cà phê Robusta", 22), ("Cold Brew Cam Sả", "Siro Đào / Vải / Dâu", 25),
                    ("Trà sữa truyền thống", "Trà đen", 15), ("Trà sữa truyền thống", "Sữa tươi không đường", 100), ("Trà sữa truyền thống", "Đường nước", 25),
                    ("Trà sữa Ô Long nướng", "Trà Ô Long", 15), ("Trà sữa Ô Long nướng", "Sữa tươi không đường", 100), ("Trà sữa Ô Long nướng", "Đường nước", 25),
                    ("Trà sữa Matcha Nhật", "Bột Matcha Nhật", 10), ("Trà sữa Matcha Nhật", "Sữa tươi không đường", 130), ("Trà sữa Matcha Nhật", "Đường nước", 20),
                    ("Sữa tươi trân châu đường đen", "Sữa tươi không đường", 150), ("Sữa tươi trân châu đường đen", "Đường nước", 30),
                    ("Hồng trà sữa Kem Cheese", "Trà đen", 15), ("Hồng trà sữa Kem Cheese", "Sữa tươi không đường", 100), ("Hồng trà sữa Kem Cheese", "Bột phô mai (Cheese Foam)", 15),
                    ("Trà đào cam sả", "Trà đen", 15), ("Trà đào cam sả", "Siro Đào / Vải / Dâu", 30),
                    ("Trà sen vàng củ năng", "Trà Ô Long", 15), ("Trà sen vàng củ năng", "Củ năng giòn", 30), ("Trà sen vàng củ năng", "Kem béo Rich / Whipping", 30),
                    ("Trà vải hoa hồng", "Trà đen", 15), ("Trà vải hoa hồng", "Siro Đào / Vải / Dâu", 30),
                    ("Trà dâu tằm pha lê tuyết", "Trà đen", 15), ("Trà dâu tằm pha lê tuyết", "Siro Đào / Vải / Dâu", 30), ("Trà dâu tằm pha lê tuyết", "Trân châu trắng 3Q", 25),
                    ("Trà ổi hồng hạt chia", "Trà đen", 15), ("Trà ổi hồng hạt chia", "Siro Đào / Vải / Dâu", 30),
                    ("Freeze Trà Xanh Matcha", "Bột Matcha Nhật", 12), ("Freeze Trà Xanh Matcha", "Sữa tươi không đường", 100), ("Freeze Trà Xanh Matcha", "Kem béo Rich / Whipping", 40),
                    ("Freeze Sô-cô-la Đá Xay", "Bột Cacao / Sô-cô-la", 20), ("Freeze Sô-cô-la Đá Xay", "Sữa tươi không đường", 100), ("Freeze Sô-cô-la Đá Xay", "Kem béo Rich / Whipping", 40),
                    ("Cookies & Cream Đá Xay", "Bánh Oreo nghiền", 30), ("Cookies & Cream Đá Xay", "Sữa tươi không đường", 100), ("Cookies & Cream Đá Xay", "Kem béo Rich / Whipping", 40),
                    ("Caramel Phin Freeze", "Bột cà phê Robusta", 20), ("Caramel Phin Freeze", "Sốt Caramel", 25), ("Caramel Phin Freeze", "Kem béo Rich / Whipping", 40),
                    ("Bánh Tiramisu", "Bánh Tiramisu", 1),
                    ("Bánh Croissant Bơ Pháp", "Bánh Croissant Bơ Pháp", 1),
                    ("Bánh Mousse Chanh Dây", "Bánh Mousse Chanh Dây", 1),
                    ("Bánh Phô Mai Cháy (Basque)", "Bánh Phô Mai Cháy", 1)
                };

                foreach (var (mon, nl, qty) in recipes)
                {
                    if (monMap.TryGetValue(mon, out int monId) && ingMap.TryGetValue(nl, out int nlId))
                    {
                        db.CongThucDinhLuongs.Add(new CongThucDinhLuong { MaMon = monId, MaNL = nlId, SoLuongCan = qty });
                    }
                }
                await db.SaveChangesAsync();
            }

            // 11. Nguyên liệu topping
            if (!await db.NguyenLieuToppings.AnyAsync())
            {
                var topMap = (await db.Toppings.ToListAsync()).ToDictionary(t => t.TenTopping, t => t.MaTopping);
                var ingMap = (await db.NguyenLieus.ToListAsync()).ToDictionary(n => n.TenNL, n => n.MaNL);

                var topRecipes = new (string Top, string NL, decimal Qty)[]
                {
                    ("Thêm Shot Espresso", "Bột cà phê Robusta", 15),
                    ("Trân châu đen", "Trân châu đen", 30),
                    ("Thạch dừa", "Thạch dừa", 30),
                    ("Kem muối (Salted Cream)", "Kem béo Rich / Whipping", 35),
                    ("Kem trứng nướng (Brûlée)", "Kem béo Rich / Whipping", 40),
                    ("Sốt Caramel", "Sốt Caramel", 20),
                    ("Đổi Sữa yến mạch (Oat Milk)", "Sữa yến mạch (Oat Milk)", 100),
                    ("Trân châu trắng 3Q", "Trân châu trắng 3Q", 30),
                    ("Kem phô mai (Cheese Foam)", "Bột phô mai (Cheese Foam)", 20),
                    ("Pudding trứng", "Pudding trứng", 1),
                    ("Củ năng giòn", "Củ năng giòn", 30),
                    ("Thạch đào / Nha đam", "Thạch đào / Nha đam", 30),
                    ("Kem tươi (Whipping Cream)", "Kem béo Rich / Whipping", 35),
                    ("Bánh Oreo nghiền", "Bánh Oreo nghiền", 20),
                    ("Sốt Sô-cô-la", "Sốt Sô-cô-la", 20)
                };

                foreach (var (top, nl, qty) in topRecipes)
                {
                    if (topMap.TryGetValue(top, out int topId) && ingMap.TryGetValue(nl, out int nlId))
                    {
                        db.NguyenLieuToppings.Add(new NguyenLieuTopping { MaNL = nlId, MaTopping = topId, SoLuongCan = qty });
                    }
                }
                await db.SaveChangesAsync();
            }
        }
    }
}
