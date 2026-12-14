USE [CafeManagementDB];
GO

-- =====================================================================
-- 1. TẠO BẢNG LIÊN KẾT DANH MỤC - TOPPING (CHỈ HIỆN TOPPING PHÙ HỢP)
-- =====================================================================
IF OBJECT_ID(N'[dbo].[DANHMUC_TOPPING]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DANHMUC_TOPPING](
        [MaDM] [int] NOT NULL,
        [MaTopping] [int] NOT NULL,
        CONSTRAINT [PK_DANHMUC_TOPPING] PRIMARY KEY CLUSTERED ([MaDM] ASC, [MaTopping] ASC),
        CONSTRAINT [FK_DANHMUC_TOPPING_DANHMUC] FOREIGN KEY ([MaDM]) REFERENCES [dbo].[DANHMUCMON]([MaDM]) ON DELETE CASCADE,
        CONSTRAINT [FK_DANHMUC_TOPPING_TOPPING] FOREIGN KEY ([MaTopping]) REFERENCES [dbo].[TOPPING]([MaTopping]) ON DELETE CASCADE
    );
END
GO

-- =====================================================================
-- 2. BỔ SUNG DANH MỤC MỚI: ĐÁ XAY (FREEZE)
-- =====================================================================
IF NOT EXISTS (SELECT 1 FROM [dbo].[DANHMUCMON] WHERE [TenDM] = N'Đá xay (Freeze)')
    INSERT INTO [dbo].[DANHMUCMON] ([TenDM]) VALUES (N'Đá xay (Freeze)');
GO

DECLARE @CatCafe INT = (SELECT TOP 1 MaDM FROM DANHMUCMON WHERE TenDM = N'Cà phê');
DECLARE @CatTraSua INT = (SELECT TOP 1 MaDM FROM DANHMUCMON WHERE TenDM = N'Trà sữa');
DECLARE @CatTraTraiCay INT = (SELECT TOP 1 MaDM FROM DANHMUCMON WHERE TenDM = N'Trà trái cây');
DECLARE @CatBanh INT = (SELECT TOP 1 MaDM FROM DANHMUCMON WHERE TenDM = N'Bánh ngọt');
DECLARE @CatDaXay INT = (SELECT TOP 1 MaDM FROM DANHMUCMON WHERE TenDM = N'Đá xay (Freeze)');

-- =====================================================================
-- 3. BỔ SUNG NGUYÊN LIỆU CHUẨN QUÁN CAFE VIỆT NAM
-- =====================================================================
DECLARE @NewIngs TABLE (TenNL NVARCHAR(100), DonViTinh NVARCHAR(20), Ton DECIMAL(18,2), MinStock DECIMAL(18,2));
INSERT INTO @NewIngs VALUES
(N'Bột Matcha Nhật', N'g', 800, 150),
(N'Bột Cacao / Sô-cô-la', N'g', 1000, 200),
(N'Trà Ô Long', N'g', 1000, 150),
(N'Kem béo Rich / Whipping', N'ml', 2500, 400),
(N'Bột phô mai (Cheese Foam)', N'g', 800, 150),
(N'Sốt Caramel', N'ml', 1200, 200),
(N'Sốt Sô-cô-la', N'ml', 1200, 200),
(N'Sữa yến mạch (Oat Milk)', N'ml', 2000, 300),
(N'Trân châu trắng 3Q', N'g', 1200, 200),
(N'Pudding trứng', N'phần', 60, 10),
(N'Củ năng giòn', N'g', 1000, 200),
(N'Thạch đào / Nha đam', N'g', 1000, 200),
(N'Bánh Oreo nghiền', N'g', 800, 150),
(N'Siro Đào / Vải / Dâu', N'ml', 2000, 300),
(N'Bánh Croissant Bơ Pháp', N'cái', 25, 5),
(N'Bánh Mousse Chanh Dây', N'cái', 20, 5),
(N'Bánh Phô Mai Cháy', N'cái', 20, 5);

INSERT INTO [dbo].[NGUYENLIEU] ([TenNL], [DonViTinh], [SoLuongTon], [MucToiThieu])
SELECT n.TenNL, n.DonViTinh, n.Ton, n.MinStock
FROM @NewIngs n
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[NGUYENLIEU] x WHERE x.TenNL = n.TenNL);

-- =====================================================================
-- 4. BỔ SUNG THỰC ĐƠN PHONG PHÚ (THE COFFEE HOUSE / HIGHLANDS / PHÚC LONG)
-- =====================================================================
DECLARE @NewItems TABLE (TenMon NVARCHAR(100), DonGia DECIMAL(18,2), MaDM INT, HinhAnh NVARCHAR(255));
INSERT INTO @NewItems VALUES
-- Cà phê
(N'Cà phê muối', 35000, @CatCafe, N'caphemuoi.jpg'),
(N'Americano đá', 35000, @CatCafe, N'americano.jpg'),
(N'Latte nghệ thuật', 45000, @CatCafe, N'latte.jpg'),
(N'Cappuccino Ý', 45000, @CatCafe, N'cappuccino.jpg'),
(N'Caramel Macchiato', 49000, @CatCafe, N'caramel_macchiato.jpg'),
(N'Cold Brew Cam Sả', 45000, @CatCafe, N'coldbrew_camsa.jpg'),
-- Trà sữa
(N'Trà sữa Ô Long nướng', 42000, @CatTraSua, N'trasua_olong.jpg'),
(N'Trà sữa Matcha Nhật', 45000, @CatTraSua, N'trasua_matcha.jpg'),
(N'Sữa tươi trân châu đường đen', 45000, @CatTraSua, N'suatuoi_tcd.jpg'),
(N'Hồng trà sữa Kem Cheese', 45000, @CatTraSua, N'hongtra_cheese.jpg'),
-- Trà trái cây
(N'Trà sen vàng củ năng', 45000, @CatTraTraiCay, N'trasenvang.jpg'),
(N'Trà vải hoa hồng', 42000, @CatTraTraiCay, N'travai.jpg'),
(N'Trà dâu tằm pha lê tuyết', 45000, @CatTraTraiCay, N'tradautam.jpg'),
(N'Trà ổi hồng hạt chia', 42000, @CatTraTraiCay, N'traoihong.jpg'),
-- Đá xay (Freeze)
(N'Freeze Trà Xanh Matcha', 55000, @CatDaXay, N'freeze_matcha.jpg'),
(N'Freeze Sô-cô-la Đá Xay', 55000, @CatDaXay, N'freeze_choco.jpg'),
(N'Cookies & Cream Đá Xay', 55000, @CatDaXay, N'cookies_cream.jpg'),
(N'Caramel Phin Freeze', 52000, @CatDaXay, N'caramel_freeze.jpg'),
-- Bánh ngọt
(N'Bánh Croissant Bơ Pháp', 32000, @CatBanh, N'croissant.jpg'),
(N'Bánh Mousse Chanh Dây', 42000, @CatBanh, N'mousse_chanhday.jpg'),
(N'Bánh Phô Mai Cháy (Basque)', 48000, @CatBanh, N'basque_cheesecake.jpg');

INSERT INTO [dbo].[MONAN] ([TenMon], [DonGia], [MaDM], [HinhAnh], [TrangThai])
SELECT m.TenMon, m.DonGia, m.MaDM, m.HinhAnh, N'ConHang'
FROM @NewItems m
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[MONAN] x WHERE x.TenMon = m.TenMon);

-- =====================================================================
-- 5. BỔ SUNG TOPPING CHUẨN THEO TỪNG NHÓM MÓN
-- =====================================================================
DECLARE @NewToppings TABLE (TenTopping NVARCHAR(100), DonGia DECIMAL(18,2));
INSERT INTO @NewToppings VALUES
(N'Kem muối (Salted Cream)', 10000),
(N'Kem trứng nướng (Brûlée)', 12000),
(N'Sốt Caramel', 8000),
(N'Đổi Sữa yến mạch (Oat Milk)', 12000),
(N'Trân châu trắng 3Q', 8000),
(N'Kem phô mai (Cheese Foam)', 10000),
(N'Pudding trứng', 10000),
(N'Củ năng giòn', 10000),
(N'Thạch đào / Nha đam', 8000),
(N'Kem tươi (Whipping Cream)', 10000),
(N'Bánh Oreo nghiền', 8000),
(N'Sốt Sô-cô-la', 8000);

INSERT INTO [dbo].[TOPPING] ([TenTopping], [DonGia])
SELECT t.TenTopping, t.DonGia
FROM @NewToppings t
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[TOPPING] x WHERE x.TenTopping = t.TenTopping);

-- =====================================================================
-- 6. GÁN TOPPING PHÙ HỢP CHO TỪNG DANH MỤC (DANHMUC_TOPPING)
-- =====================================================================
DELETE FROM [dbo].[DANHMUC_TOPPING];

DECLARE @Map TABLE (MaDM INT, TenTopping NVARCHAR(100));
INSERT INTO @Map VALUES
-- 1. Cà phê: KHÔNG có trân châu đen, thạch dừa!
(@CatCafe, N'Thêm Shot Espresso'),
(@CatCafe, N'Kem muối (Salted Cream)'),
(@CatCafe, N'Kem trứng nướng (Brûlée)'),
(@CatCafe, N'Sốt Caramel'),
(@CatCafe, N'Đổi Sữa yến mạch (Oat Milk)'),
-- 2. Trà sữa
(@CatTraSua, N'Trân châu đen'),
(@CatTraSua, N'Trân châu trắng 3Q'),
(@CatTraSua, N'Thạch dừa'),
(@CatTraSua, N'Pudding trứng'),
(@CatTraSua, N'Kem phô mai (Cheese Foam)'),
(@CatTraSua, N'Kem trứng nướng (Brûlée)'),
(@CatTraSua, N'Đổi Sữa yến mạch (Oat Milk)'),
-- 3. Trà trái cây
(@CatTraTraiCay, N'Trân châu trắng 3Q'),
(@CatTraTraiCay, N'Thạch dừa'),
(@CatTraTraiCay, N'Củ năng giòn'),
(@CatTraTraiCay, N'Thạch đào / Nha đam'),
(@CatTraTraiCay, N'Kem phô mai (Cheese Foam)'),
-- 5. Đá xay (Freeze)
(@CatDaXay, N'Kem tươi (Whipping Cream)'),
(@CatDaXay, N'Sốt Caramel'),
(@CatDaXay, N'Sốt Sô-cô-la'),
(@CatDaXay, N'Bánh Oreo nghiền'),
(@CatDaXay, N'Thêm Shot Espresso'),
-- 4. Bánh ngọt (chỉ sốt/kem ăn kèm)
(@CatBanh, N'Kem tươi (Whipping Cream)'),
(@CatBanh, N'Sốt Caramel'),
(@CatBanh, N'Sốt Sô-cô-la');

INSERT INTO [dbo].[DANHMUC_TOPPING] ([MaDM], [MaTopping])
SELECT DISTINCT mp.MaDM, t.MaTopping
FROM @Map mp
JOIN [dbo].[TOPPING] t ON t.TenTopping = mp.TenTopping
WHERE mp.MaDM IS NOT NULL;

-- =====================================================================
-- 7. GÁN CÔNG THỨC ĐỊNH LƯỢNG CHO CÁC MÓN & TOPPING MỚI
-- =====================================================================
DECLARE @IngCafe INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bột cà phê Robusta');
DECLARE @IngSuaDac INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Sữa đặc');
DECLARE @IngSuaTuoi INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Sữa tươi không đường');
DECLARE @IngTraDen INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Trà đen');
DECLARE @IngDuong INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Đường nước');
DECLARE @IngMatcha INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bột Matcha Nhật');
DECLARE @IngCacao INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bột Cacao / Sô-cô-la');
DECLARE @IngOLong INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Trà Ô Long');
DECLARE @IngKemBeo INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Kem béo Rich / Whipping');
DECLARE @IngCheese INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bột phô mai (Cheese Foam)');
DECLARE @IngCaramel INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Sốt Caramel');
DECLARE @IngChoco INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Sốt Sô-cô-la');
DECLARE @IngOat INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Sữa yến mạch (Oat Milk)');
DECLARE @IngTC3Q INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Trân châu trắng 3Q');
DECLARE @IngPudding INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Pudding trứng');
DECLARE @IngCuNang INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Củ năng giòn');
DECLARE @IngThachDao INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Thạch đào / Nha đam');
DECLARE @IngOreo INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bánh Oreo nghiền');
DECLARE @IngSiro INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Siro Đào / Vải / Dâu');
DECLARE @IngCroissant INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bánh Croissant Bơ Pháp');
DECLARE @IngMousse INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bánh Mousse Chanh Dây');
DECLARE @IngBasque INT = (SELECT TOP 1 MaNL FROM NGUYENLIEU WHERE TenNL = N'Bánh Phô Mai Cháy');

DECLARE @Recipes TABLE (TenMon NVARCHAR(100), MaNL INT, Qty DECIMAL(18,2));
INSERT INTO @Recipes VALUES
(N'Cà phê muối', @IngCafe, 20), (N'Cà phê muối', @IngSuaDac, 25), (N'Cà phê muối', @IngKemBeo, 35),
(N'Americano đá', @IngCafe, 20), (N'Americano đá', @IngDuong, 10),
(N'Latte nghệ thuật', @IngCafe, 18), (N'Latte nghệ thuật', @IngSuaTuoi, 140),
(N'Cappuccino Ý', @IngCafe, 18), (N'Cappuccino Ý', @IngSuaTuoi, 120),
(N'Caramel Macchiato', @IngCafe, 18), (N'Caramel Macchiato', @IngSuaTuoi, 120), (N'Caramel Macchiato', @IngCaramel, 20),
(N'Cold Brew Cam Sả', @IngCafe, 22), (N'Cold Brew Cam Sả', @IngSiro, 25),
(N'Trà sữa Ô Long nướng', @IngOLong, 15), (N'Trà sữa Ô Long nướng', @IngSuaTuoi, 100), (N'Trà sữa Ô Long nướng', @IngDuong, 25),
(N'Trà sữa Matcha Nhật', @IngMatcha, 10), (N'Trà sữa Matcha Nhật', @IngSuaTuoi, 130), (N'Trà sữa Matcha Nhật', @IngDuong, 20),
(N'Sữa tươi trân châu đường đen', @IngSuaTuoi, 150), (N'Sữa tươi trân châu đường đen', @IngDuong, 30),
(N'Hồng trà sữa Kem Cheese', @IngTraDen, 15), (N'Hồng trà sữa Kem Cheese', @IngSuaTuoi, 100), (N'Hồng trà sữa Kem Cheese', @IngCheese, 15),
(N'Trà sen vàng củ năng', @IngOLong, 15), (N'Trà sen vàng củ năng', @IngCuNang, 30), (N'Trà sen vàng củ năng', @IngKemBeo, 30),
(N'Trà vải hoa hồng', @IngTraDen, 15), (N'Trà vải hoa hồng', @IngSiro, 30),
(N'Trà dâu tằm pha lê tuyết', @IngTraDen, 15), (N'Trà dâu tằm pha lê tuyết', @IngSiro, 30), (N'Trà dâu tằm pha lê tuyết', @IngTC3Q, 25),
(N'Trà ổi hồng hạt chia', @IngTraDen, 15), (N'Trà ổi hồng hạt chia', @IngSiro, 30),
(N'Freeze Trà Xanh Matcha', @IngMatcha, 12), (N'Freeze Trà Xanh Matcha', @IngSuaTuoi, 100), (N'Freeze Trà Xanh Matcha', @IngKemBeo, 40),
(N'Freeze Sô-cô-la Đá Xay', @IngCacao, 20), (N'Freeze Sô-cô-la Đá Xay', @IngSuaTuoi, 100), (N'Freeze Sô-cô-la Đá Xay', @IngKemBeo, 40),
(N'Cookies & Cream Đá Xay', @IngOreo, 30), (N'Cookies & Cream Đá Xay', @IngSuaTuoi, 100), (N'Cookies & Cream Đá Xay', @IngKemBeo, 40),
(N'Caramel Phin Freeze', @IngCafe, 20), (N'Caramel Phin Freeze', @IngCaramel, 25), (N'Caramel Phin Freeze', @IngKemBeo, 40),
(N'Bánh Croissant Bơ Pháp', @IngCroissant, 1),
(N'Bánh Mousse Chanh Dây', @IngMousse, 1),
(N'Bánh Phô Mai Cháy (Basque)', @IngBasque, 1);

INSERT INTO [dbo].[CONGTHUCDINHLUONG] ([MaMon], [MaNL], [SoLuongCan])
SELECT m.MaMon, r.MaNL, r.Qty
FROM @Recipes r
JOIN [dbo].[MONAN] m ON m.TenMon = r.TenMon
WHERE r.MaNL IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM [dbo].[CONGTHUCDINHLUONG] c WHERE c.MaMon = m.MaMon AND c.MaNL = r.MaNL);

DECLARE @TopRecipes TABLE (TenTopping NVARCHAR(100), MaNL INT, Qty DECIMAL(18,2));
INSERT INTO @TopRecipes VALUES
(N'Kem muối (Salted Cream)', @IngKemBeo, 35),
(N'Kem trứng nướng (Brûlée)', @IngKemBeo, 40),
(N'Sốt Caramel', @IngCaramel, 20),
(N'Đổi Sữa yến mạch (Oat Milk)', @IngOat, 100),
(N'Trân châu trắng 3Q', @IngTC3Q, 30),
(N'Kem phô mai (Cheese Foam)', @IngCheese, 20),
(N'Pudding trứng', @IngPudding, 1),
(N'Củ năng giòn', @IngCuNang, 30),
(N'Thạch đào / Nha đam', @IngThachDao, 30),
(N'Kem tươi (Whipping Cream)', @IngKemBeo, 35),
(N'Bánh Oreo nghiền', @IngOreo, 20),
(N'Sốt Sô-cô-la', @IngChoco, 20);

INSERT INTO [dbo].[NGUYENLIEU_TOPPING] ([MaNL], [MaTopping], [SoLuongCan])
SELECT tr.MaNL, t.MaTopping, tr.Qty
FROM @TopRecipes tr
JOIN [dbo].[TOPPING] t ON t.TenTopping = tr.TenTopping
WHERE tr.MaNL IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM [dbo].[NGUYENLIEU_TOPPING] x WHERE x.MaNL = tr.MaNL AND x.MaTopping = t.MaTopping);

SELECT
    (SELECT COUNT(*) FROM DANHMUCMON) AS SoDanhMuc,
    (SELECT COUNT(*) FROM MONAN) AS SoMonAn,
    (SELECT COUNT(*) FROM TOPPING) AS SoTopping,
    (SELECT COUNT(*) FROM DANHMUC_TOPPING) AS SoLienKetTopping,
    (SELECT COUNT(*) FROM NGUYENLIEU) AS SoNguyenLieu;
GO
