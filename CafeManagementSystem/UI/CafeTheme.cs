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
    }
}
