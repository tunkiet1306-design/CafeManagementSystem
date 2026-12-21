using System.Drawing.Drawing2D;

namespace CafeManagementSystem.UI
{
    public static class CafeTheme
    {
        // Bảng màu Espresso & Latte hiện đại
        public static readonly Color EspressoDark = Color.FromArgb(40, 26, 20);      // #281A14 - Hero / Sidebar
        public static readonly Color EspressoMid = Color.FromArgb(72, 46, 35);       // #482E23 - Gradient / Hover
        public static readonly Color CoffeePrimary = Color.FromArgb(111, 72, 50);    // #6F4832 - Nút chính
        public static readonly Color CoffeeHover = Color.FromArgb(90, 56, 38);       // #5A3826
        public static readonly Color CaramelAccent = Color.FromArgb(204, 138, 86);   // #CC8A56 - Điểm nhấn vàng nâu
        public static readonly Color CreamBg = Color.FromArgb(249, 246, 241);        // #F9F6F1 - Nền app ấm
        public static readonly Color SurfaceWhite = Color.White;                      // #FFFFFF - Thẻ Card
        public static readonly Color SoftInputBg = Color.FromArgb(250, 249, 247);    // #FAF9F7
        public static readonly Color BorderNormal = Color.FromArgb(224, 214, 204);   // #E0D6CC
        public static readonly Color TextPrimary = Color.FromArgb(44, 33, 27);       // #2C211B
        public static readonly Color TextSecondary = Color.FromArgb(120, 106, 98);   // #786A62
        public static readonly Color SuccessGreen = Color.FromArgb(34, 139, 94);     // #228B5E
        public static readonly Color SuccessHover = Color.FromArgb(26, 115, 77);
        public static readonly Color DangerRed = Color.FromArgb(209, 67, 67);        // #D14343
        public static readonly Color WarningAmber = Color.FromArgb(217, 130, 43);    // #D9822B
        public static readonly Color InfoBlue = Color.FromArgb(43, 108, 176);        // #2B6CB0

        // Soft Semantic Pill Tokens (tương phản WCAG AA/AAA >= 7:1)
        public static readonly Color SoftSuccessBg = Color.FromArgb(236, 253, 245);    // #ECFDF5
        public static readonly Color SoftSuccessText = Color.FromArgb(6, 95, 70);      // #065F46
        public static readonly Color SoftSuccessBorder = Color.FromArgb(167, 243, 208);

        public static readonly Color SoftWarningBg = Color.FromArgb(254, 243, 199);    // #FEF3C7
        public static readonly Color SoftWarningText = Color.FromArgb(146, 64, 14);    // #92400E
        public static readonly Color SoftWarningBorder = Color.FromArgb(253, 230, 138);

        public static readonly Color SoftDangerBg = Color.FromArgb(254, 242, 242);     // #FEF2F2
        public static readonly Color SoftDangerText = Color.FromArgb(153, 27, 27);     // #991B1B
        public static readonly Color SoftDangerBorder = Color.FromArgb(254, 202, 202);

        public static readonly Color SoftInfoBg = Color.FromArgb(239, 246, 255);       // #EFF6FF
        public static readonly Color SoftInfoText = Color.FromArgb(30, 64, 175);       // #1E40AF
        public static readonly Color SoftInfoBorder = Color.FromArgb(191, 219, 254);

        public static readonly Color SoftCoffeeBg = Color.FromArgb(245, 236, 229);     // #F5ECE5
        public static readonly Color SoftCoffeeText = Color.FromArgb(90, 56, 38);      // #5A3826
        public static readonly Color SoftCoffeeBorder = Color.FromArgb(230, 211, 195);

        public static readonly Color SoftNeutralBg = Color.FromArgb(245, 242, 238);    // #F5F2EE
        public static readonly Color SoftNeutralText = Color.FromArgb(92, 79, 71);     // #5C4F47
        public static readonly Color SoftNeutralBorder = Color.FromArgb(224, 214, 204);

        // Màu nút Ghost trên nền Header tối (EspressoDark)
        public static readonly Color HeaderGhostBg = Color.FromArgb(54, 36, 28);
        public static readonly Color HeaderGhostHover = Color.FromArgb(78, 52, 40);
        public static readonly Color HeaderGhostBorder = Color.FromArgb(120, 92, 76);

        public enum SemanticTone
        {
            Success,
            Warning,
            Danger,
            Info,
            Coffee,
            Neutral
        }

        public enum CafeIconKind
        {
            Coffee,
            Bolt,
            QrCode,
            Settings,
            Bell,
            Bag,
            Table,
            Receipt,
            Support,
            Menu,
            Box,
            Tag,
            Users,
            Chart,
            Network,
            Wallet
        }

        public static (Color Back, Color Fore, Color Border) GetSemanticColors(SemanticTone tone) => tone switch
        {
            SemanticTone.Success => (SoftSuccessBg, SoftSuccessText, SoftSuccessBorder),
            SemanticTone.Warning => (SoftWarningBg, SoftWarningText, SoftWarningBorder),
            SemanticTone.Danger => (SoftDangerBg, SoftDangerText, SoftDangerBorder),
            SemanticTone.Info => (SoftInfoBg, SoftInfoText, SoftInfoBorder),
            SemanticTone.Coffee => (SoftCoffeeBg, SoftCoffeeText, SoftCoffeeBorder),
            _ => (SoftNeutralBg, SoftNeutralText, SoftNeutralBorder)
        };

        public static Font FontHeading(float size = 18f) => new("Segoe UI", size, FontStyle.Bold);
        public static Font FontSubHeading(float size = 12f) => new("Segoe UI Semibold", size, FontStyle.Bold);
        public static Font FontBody(float size = 10f) => new("Segoe UI", size, FontStyle.Regular);
        public static Font FontBodyBold(float size = 10f) => new("Segoe UI Semibold", size, FontStyle.Bold);
        public static Font FontSmall(float size = 9f) => new("Segoe UI", size, FontStyle.Regular);

        // Chuẩn hóa kích thước pixel theo DPI màn hình hiện tại (100% / 125% / 150%) cho các control tạo động sau Load
        public static int Scale(Control? control, int px)
        {
            float factor = (control?.DeviceDpi ?? 96) / 96f;
            return (int)Math.Round(px * factor);
        }

        /// <summary>
        /// Gỡ bỏ và Dispose toàn bộ control con để tránh rò rỉ GDI+/HWND handle khi render danh sách lặp lại.
        /// </summary>
        public static void DisposeChildren(Control? container)
        {
            if (container == null || container.IsDisposed) return;
            while (container.Controls.Count > 0)
            {
                var child = container.Controls[0];
                container.Controls.RemoveAt(0);
                child.Dispose();
            }
        }

        public static GraphicsPath CreateRoundedPath(Rectangle rect, int radius)
        {
            var path = new GraphicsPath();
            if (rect.Width <= 0 || rect.Height <= 0)
                return path;

            int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            if (radius <= 0 || d <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }

            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // Vẽ biểu tượng tách cà phê vector sắc nét bằng GDI+ (không cần file ảnh ngoài)
        public static void DrawCoffeeLogo(Graphics g, int x, int y, int size)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Vòng tròn nền nhẹ phía sau logo
            using var circleBrush = new SolidBrush(Color.FromArgb(38, CaramelAccent));
            g.FillEllipse(circleBrush, x, y, size, size);

            using var cupPen = new Pen(CaramelAccent, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var cupFill = new SolidBrush(Color.FromArgb(245, 234, 222));

            // Thân tách
            int cupW = (int)(size * 0.44);
            int cupH = (int)(size * 0.34);
            int cupX = x + (int)(size * 0.24);
            int cupY = y + (int)(size * 0.40);

            using var cupPath = new GraphicsPath();
            cupPath.AddLine(cupX, cupY, cupX + cupW, cupY);
            cupPath.AddLine(cupX + cupW, cupY, cupX + cupW - 4, cupY + cupH - 6);
            cupPath.AddArc(cupX + 4, cupY + cupH - 14, cupW - 8, 14, 0, 180);
            cupPath.CloseFigure();
            g.FillPath(cupFill, cupPath);

            // Quai tách
            g.DrawArc(cupPen, cupX + cupW - 4, cupY + 4, (int)(size * 0.16), (int)(size * 0.18), -90, 180);

            // Đĩa lót
            g.DrawLine(cupPen, cupX - 5, cupY + cupH + 4, cupX + cupW + 8, cupY + cupH + 4);

            // Khói cà phê bốc lên
            using var steamPen = new Pen(Color.FromArgb(220, CaramelAccent), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            int sY = cupY - 5;
            g.DrawBezier(steamPen, cupX + 8, sY, cupX + 4, sY - 7, cupX + 12, sY - 12, cupX + 8, sY - 17);
            g.DrawBezier(steamPen, cupX + cupW / 2, sY - 2, cupX + cupW / 2 - 4, sY - 9, cupX + cupW / 2 + 4, sY - 14, cupX + cupW / 2, sY - 19);
            g.DrawBezier(steamPen, cupX + cupW - 8, sY, cupX + cupW - 12, sY - 7, cupX + cupW - 4, sY - 12, cupX + cupW - 8, sY - 17);
        }

        /// <summary>
        /// Vẽ icon vector GDI+ sắc nét thay thế emoji để đồng bộ giao diện trên mọi phiên bản Windows và DPI.
        /// </summary>
        public static void DrawVectorIcon(Graphics g, CafeIconKind kind, Rectangle bounds, Color color, float stroke = 1.7f)
        {
            if (bounds.Width < 6 || bounds.Height < 6) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float x = bounds.X;
            float y = bounds.Y;
            float w = bounds.Width;
            float h = bounds.Height;
            float u = Math.Min(w, h) / 24f;
            float ox = x + (w - 24f * u) / 2f;
            float oy = y + (h - 24f * u) / 2f;

            PointF P(float px, float py) => new(ox + px * u, oy + py * u);
            RectangleF R(float px, float py, float pw, float ph) => new(ox + px * u, oy + py * u, pw * u, ph * u);

            using var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

            switch (kind)
            {
                case CafeIconKind.Coffee:
                    g.DrawRectangle(pen, ox + 4f * u, oy + 9f * u, 12f * u, 9f * u);
                    g.DrawArc(pen, R(15f, 10f, 5f, 6f), -90, 180);
                    g.DrawLine(pen, P(3f, 20f), P(17f, 20f));
                    g.DrawLine(pen, P(7f, 4f), P(7f, 6.5f));
                    g.DrawLine(pen, P(10f, 3.5f), P(10f, 6.5f));
                    g.DrawLine(pen, P(13f, 4f), P(13f, 6.5f));
                    break;

                case CafeIconKind.Bolt:
                    g.DrawLines(pen, new[] { P(13f, 3f), P(6f, 13f), P(12f, 13f), P(11f, 21f), P(18f, 11f), P(12f, 11f), P(13f, 3f) });
                    break;

                case CafeIconKind.QrCode:
                    g.DrawRectangle(pen, ox + 4f * u, oy + 4f * u, 6f * u, 6f * u);
                    g.DrawRectangle(pen, ox + 14f * u, oy + 4f * u, 6f * u, 6f * u);
                    g.DrawRectangle(pen, ox + 4f * u, oy + 14f * u, 6f * u, 6f * u);
                    g.DrawLine(pen, P(14f, 14f), P(17f, 14f));
                    g.DrawLine(pen, P(17f, 14f), P(17f, 20f));
                    g.DrawLine(pen, P(14f, 20f), P(20f, 20f));
                    break;

                case CafeIconKind.Settings:
                    g.DrawEllipse(pen, R(8.5f, 8.5f, 7f, 7f));
                    for (int a = 0; a < 360; a += 45)
                    {
                        double rad = a * Math.PI / 180.0;
                        float x1 = 12f + (float)(Math.Cos(rad) * 6.5);
                        float y1 = 12f + (float)(Math.Sin(rad) * 6.5);
                        float x2 = 12f + (float)(Math.Cos(rad) * 9.5);
                        float y2 = 12f + (float)(Math.Sin(rad) * 9.5);
                        g.DrawLine(pen, P(x1, y1), P(x2, y2));
                    }
                    break;

                case CafeIconKind.Bell:
                    g.DrawArc(pen, R(6f, 4f, 12f, 12f), 180, 180);
                    g.DrawLine(pen, P(6f, 10f), P(5f, 16f));
                    g.DrawLine(pen, P(18f, 10f), P(19f, 16f));
                    g.DrawLine(pen, P(4f, 16.5f), P(20f, 16.5f));
                    g.DrawArc(pen, R(10f, 17f, 4f, 3.5f), 0, 180);
                    break;

                case CafeIconKind.Bag:
                    g.DrawRectangle(pen, ox + 5f * u, oy + 8f * u, 14f * u, 12f * u);
                    g.DrawArc(pen, R(8.5f, 4f, 7f, 7f), 180, 180);
                    break;

                case CafeIconKind.Table:
                    g.DrawLine(pen, P(4f, 8f), P(20f, 8f));
                    g.DrawLine(pen, P(6f, 8f), P(6f, 19f));
                    g.DrawLine(pen, P(18f, 8f), P(18f, 19f));
                    g.DrawLine(pen, P(9f, 13f), P(15f, 13f));
                    break;

                case CafeIconKind.Receipt:
                    g.DrawRectangle(pen, ox + 6f * u, oy + 4f * u, 12f * u, 16f * u);
                    g.DrawLine(pen, P(9f, 9f), P(15f, 9f));
                    g.DrawLine(pen, P(9f, 13f), P(15f, 13f));
                    g.DrawLine(pen, P(9f, 17f), P(13f, 17f));
                    break;

                case CafeIconKind.Support:
                    g.DrawArc(pen, R(5f, 4f, 14f, 13f), 180, 180);
                    g.DrawLine(pen, P(5f, 10f), P(5f, 15f));
                    g.DrawLine(pen, P(19f, 10f), P(19f, 15f));
                    g.DrawArc(pen, R(12f, 14f, 7f, 5f), 0, 90);
                    break;

                case CafeIconKind.Menu:
                    g.DrawRectangle(pen, ox + 5f * u, oy + 4f * u, 14f * u, 16f * u);
                    g.DrawLine(pen, P(9f, 9f), P(16f, 9f));
                    g.DrawLine(pen, P(9f, 13f), P(16f, 13f));
                    g.DrawLine(pen, P(9f, 17f), P(14f, 17f));
                    break;

                case CafeIconKind.Box:
                    g.DrawRectangle(pen, ox + 4.5f * u, oy + 7f * u, 15f * u, 12f * u);
                    g.DrawLine(pen, P(4.5f, 11f), P(19.5f, 11f));
                    g.DrawLine(pen, P(10f, 14.5f), P(14f, 14.5f));
                    break;

                case CafeIconKind.Tag:
                    g.DrawLines(pen, new[] { P(4f, 12f), P(12f, 4f), P(20f, 4f), P(20f, 12f), P(12f, 20f), P(4f, 12f) });
                    g.DrawEllipse(pen, R(14.5f, 7.5f, 2.5f, 2.5f));
                    break;

                case CafeIconKind.Users:
                    g.DrawEllipse(pen, R(7.5f, 5f, 6f, 6f));
                    g.DrawArc(pen, R(4.5f, 13f, 12f, 7f), 180, 180);
                    g.DrawArc(pen, R(13f, 6f, 5f, 5f), -60, 180);
                    g.DrawArc(pen, R(14f, 13.5f, 6f, 5.5f), 270, 90);
                    break;

                case CafeIconKind.Chart:
                    g.DrawLine(pen, P(4f, 19f), P(20f, 19f));
                    g.DrawLine(pen, P(7.5f, 19f), P(7.5f, 13f));
                    g.DrawLine(pen, P(12f, 19f), P(12f, 8f));
                    g.DrawLine(pen, P(16.5f, 19f), P(16.5f, 5f));
                    break;

                case CafeIconKind.Network:
                    g.DrawArc(pen, R(3f, 5f, 18f, 18f), 225, 90);
                    g.DrawArc(pen, R(6.5f, 9f, 11f, 11f), 225, 90);
                    g.DrawEllipse(pen, R(10.5f, 15.5f, 3f, 3f));
                    break;

                case CafeIconKind.Wallet:
                    g.DrawRectangle(pen, ox + 3.5f * u, oy + 6f * u, 17f * u, 13f * u);
                    g.DrawLine(pen, P(3.5f, 9.5f), P(20.5f, 9.5f));
                    g.DrawRectangle(pen, ox + 14.5f * u, oy + 12f * u, 6f * u, 4f * u);
                    g.DrawEllipse(pen, R(16f, 13.3f, 1.4f, 1.4f));
                    break;
            }
        }
    }
}
