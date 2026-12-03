using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Media;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class FrmManagerMain : Form
    {
        private Panel pnlSidebar = null!;
        private Panel pnlMain = null!;
        private Panel pnlHeader = null!;
        private Panel pnlToastBanner = null!;
        private Panel pnlContent = null!;

        private Label lblPageTitle = null!;
        private Label lblPageSubtitle = null!;
        private NotificationBellButton btnBell = null!;

        // Toast Banner controls
        private Label lblToastIcon = null!;
        private Label lblToastMessage = null!;
        private RoundedButton btnToastAction = null!;
        private Label btnToastClose = null!;
        private string? _toastTargetModule;
        private readonly System.Windows.Forms.Timer _toastAutoHideTimer = new();

        // Notification Drawer
        private RoundedPanel pnlNotifDrawer = null!;
        private FlowLayoutPanel flpNotifItems = null!;
        private Label lblNotifEmpty = null!;
        private readonly List<ManagerNotificationItem> _notifications = new();
        private int _unreadNotifCount = 0;

        // Navigation & Module Cache
        private readonly Dictionary<string, SidebarNavItem> _navItems = new();
        private readonly Dictionary<string, UserControl> _moduleCache = new();
        private readonly Dictionary<string, (string Title, string Subtitle)> _moduleMeta = new()
        {
            ["tables"] = ("Sơ đồ bàn thời gian thực", "Quản lý trạng thái bàn, chuyển bàn, gộp bàn, tách bàn và gọi thanh toán"),
            ["orders"] = ("Tiếp nhận & Duyệt đơn hàng", "Kiểm duyệt đơn từ bàn, tự động trừ định lượng kho và đẩy xuống quầy pha chế KDS"),
            ["support"] = ("Yêu cầu hỗ trợ tại bàn", "Theo dõi và xử lý kịp thời các yêu cầu gọi phục vụ / thanh toán từ khách hàng"),
            ["admin_menu"] = ("Quản trị Thực đơn & Công thức", "Danh mục món, sản phẩm, topping và định lượng nguyên liệu (Module Bước 7)"),
            ["admin_inventory"] = ("Quản lý Kho & Định lượng", "Theo dõi tồn kho nguyên liệu, cảnh báo mức tối thiểu và phiếu nhập/xuất (Module Bước 7)"),
            ["admin_staff"] = ("Quản lý Nhân sự", "Tài khoản Quản lý, Thu ngân, Pha chế và phân quyền ca làm việc (Module Bước 7)"),
            ["admin_promo"] = ("Quản lý Khuyến mãi & Voucher", "Thiết lập mã giảm giá, điều kiện đơn tối thiểu và thời hạn áp dụng (Module Bước 7)"),
            ["admin_reports"] = ("Thống kê & Báo cáo Doanh thu", "KPI vận hành, biểu đồ doanh thu theo ngày và Top món bán chạy (Module Bước 7)")
        };

        private string _activeModuleKey = string.Empty;
        private bool _isAdmin;

        public FrmManagerMain()
        {
            _isAdmin = AppSession.CurrentUser?.RoleId == 1;
            DoubleBuffered = true;

            _toastAutoHideTimer.Interval = 8000;
            _toastAutoHideTimer.Tick += (s, e) =>
            {
                _toastAutoHideTimer.Stop();
                if (!IsDisposed) pnlToastBanner.Visible = false;
            };

            BuildUI();
            SubscribeSignalR();

            Load += async (s, e) =>
            {
                SwitchModule("tables");
                await RefreshBadgesAsync();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            string roleLabel = _isAdmin ? "Quản lý (Admin)" : "Thu ngân (POS)";
            Text = $"CAFE POS — {roleLabel} • {AppSession.CurrentUser?.FullName ?? "Nhân viên"}";
            ClientSize = new Size(1360, 780);
            MinimumSize = new Size(1180, 680);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            BuildSidebar();
            BuildMainArea();
            BuildNotificationDrawer();

            Controls.Add(pnlMain);
            Controls.Add(pnlSidebar);
            Controls.Add(pnlNotifDrawer);
            pnlNotifDrawer.BringToFront();

            Resize += (s, e) => PositionNotificationDrawer();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
            PositionNotificationDrawer();
        }

        private void BuildSidebar()
        {
            pnlSidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 258,
                BackColor = CafeTheme.EspressoDark
            };

            // 1. Header Logo Branding
            var pnlBrand = new Panel
            {
                Dock = DockStyle.Top,
                Height = 86,
                BackColor = Color.Transparent
            };
            pnlBrand.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                CafeTheme.DrawCoffeeLogo(e.Graphics, 18, 18, 46);
                using var divider = new Pen(Color.FromArgb(66, 47, 38), 1f);
                e.Graphics.DrawLine(divider, 16, pnlBrand.Height - 1, pnlBrand.Width - 16, pnlBrand.Height - 1);
            };

            var lblBrandTitle = new Label
            {
                Text = "CAFE POS",
                Font = new Font("Segoe UI", 14.5f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(74, 18),
                Size = new Size(172, 26)
            };

            var lblBrandSub = new Label
            {
                Text = _isAdmin ? "QUẢN TRỊ & VẬN HÀNH" : "QUẦY THU NGÂN",
                Font = new Font("Segoe UI Semibold", 8.2f, FontStyle.Bold),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(75, 45),
                Size = new Size(170, 20)
            };
            pnlBrand.Controls.AddRange(new Control[] { lblBrandTitle, lblBrandSub });

            // 2. Footer nút Đăng xuất
            var pnlSidebarFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 76,
                BackColor = Color.Transparent,
                Padding = new Padding(16, 14, 16, 16)
            };
            pnlSidebarFooter.Paint += (s, e) =>
            {
                using var divider = new Pen(Color.FromArgb(66, 47, 38), 1f);
                e.Graphics.DrawLine(divider, 16, 0, pnlSidebarFooter.Width - 16, 0);
            };

            var btnLogout = new RoundedButton
            {
                Text = "ĐĂNG XUẤT",
                Dock = DockStyle.Fill,
                BorderRadius = 9,
                NormalColor = Color.FromArgb(88, 52, 42),
                HoverColor = CafeTheme.DangerRed,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.White
            };
            btnLogout.Click += (s, e) =>
            {
                var confirm = MessageBox.Show(
                    "Bạn có chắc muốn đăng xuất khỏi phiên làm việc hiện tại?",
                    "Xác nhận đăng xuất",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm == DialogResult.Yes)
                {
                    Close();
                }
            };
            pnlSidebarFooter.Controls.Add(btnLogout);

            // 3. Danh sách điều hướng phân quyền
            var pnlNavScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.Transparent
            };

            int y = 14;
            y = AddSidebarSectionHeader(pnlNavScroll, "VẬN HÀNH TẠI QUẦY", y);
            y = AddSidebarButton(pnlNavScroll, "tables", "Sơ đồ bàn", "●", y);
            y = AddSidebarButton(pnlNavScroll, "orders", "Tiếp nhận & Duyệt đơn", "▤", y);
            y = AddSidebarButton(pnlNavScroll, "support", "Yêu cầu hỗ trợ", "☎", y);

            // CHỈ RoleId == 1 (Quản lý / Admin) mới hiển thị nhóm QUẢN TRỊ
            if (_isAdmin)
            {
                y += 10;
                var sep = new Panel
                {
                    Location = new Point(18, y),
                    Size = new Size(222, 1),
                    BackColor = Color.FromArgb(66, 47, 38)
                };
                pnlNavScroll.Controls.Add(sep);
                y += 14;

                y = AddSidebarSectionHeader(pnlNavScroll, "QUẢN TRỊ HỆ THỐNG", y);
                y = AddSidebarButton(pnlNavScroll, "admin_menu", "Thực đơn & Công thức", "☕", y);
                y = AddSidebarButton(pnlNavScroll, "admin_inventory", "Quản lý Kho", "◫", y);
                y = AddSidebarButton(pnlNavScroll, "admin_staff", "Nhân sự", "♟", y);
                y = AddSidebarButton(pnlNavScroll, "admin_promo", "Khuyến mãi", "★", y);
                y = AddSidebarButton(pnlNavScroll, "admin_reports", "Thống kê & Báo cáo", "▲", y);
            }

            pnlSidebar.Controls.Add(pnlNavScroll);
            pnlSidebar.Controls.Add(pnlSidebarFooter);
            pnlSidebar.Controls.Add(pnlBrand);
        }

        private int AddSidebarSectionHeader(Panel container, string text, int y)
        {
            var lbl = new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                ForeColor = Color.FromArgb(182, 160, 144),
                BackColor = Color.Transparent,
                Location = new Point(18, y),
                Size = new Size(222, 20)
            };
            container.Controls.Add(lbl);
            return y + 26;
        }

        private int AddSidebarButton(Panel container, string key, string text, string glyph, int y)
        {
            var item = new SidebarNavItem(key, text, glyph)
            {
                Location = new Point(12, y),
                Size = new Size(234, 44)
            };
            item.Click += (s, e) => SwitchModule(key);
            _navItems[key] = item;
            container.Controls.Add(item);
            return y + 50;
        }

        private void BuildMainArea()
        {
            pnlMain = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = CafeTheme.CreamBg
            };

            // 1. Top Header Bar
            pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = CafeTheme.SurfaceWhite
            };
            pnlHeader.Paint += (s, e) =>
            {
                using var pen = new Pen(CafeTheme.BorderNormal, 1f);
                e.Graphics.DrawLine(pen, 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
            };

            lblPageTitle = new Label
            {
                Text = "Sơ đồ bàn thời gian thực",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(22, 11),
                AutoSize = true
            };

            lblPageSubtitle = new Label
            {
                Text = "Quản lý vận hành quầy thời gian thực qua SignalR",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(23, 41),
                AutoSize = true
            };

            var pnlHeaderRight = new Panel
            {
                Dock = DockStyle.Right,
                Width = 460,
                BackColor = Color.Transparent
            };

            btnBell = new NotificationBellButton
            {
                Location = new Point(12, 15),
                Size = new Size(146, 42)
            };
            btnBell.Click += (s, e) => ToggleNotificationDrawer();

            var userCard = new RoundedPanel
            {
                Location = new Point(170, 12),
                Size = new Size(272, 48),
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };

            string fullName = AppSession.CurrentUser?.FullName ?? "Nhân viên Quầy";
            string roleName = !string.IsNullOrWhiteSpace(AppSession.CurrentUser?.RoleName)
                ? AppSession.CurrentUser.RoleName
                : (_isAdmin ? "Quản lý" : "Thu ngân");

            var lblUserName = new Label
            {
                Text = fullName,
                Font = CafeTheme.FontBodyBold(9.8f),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(14, 6),
                Size = new Size(165, 20),
                AutoEllipsis = true
            };

            var lblSignalStatus = new Label
            {
                Text = "● Real-time SignalR",
                Font = CafeTheme.FontSmall(8f),
                ForeColor = CafeTheme.SuccessGreen,
                BackColor = Color.Transparent,
                Location = new Point(14, 26),
                Size = new Size(155, 16)
            };

            var lblRolePill = new Label
            {
                Text = roleName.ToUpperInvariant(),
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = _isAdmin ? CafeTheme.CaramelAccent : CafeTheme.InfoBlue,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(182, 12),
                Size = new Size(78, 24)
            };

            userCard.Controls.AddRange(new Control[] { lblUserName, lblSignalStatus, lblRolePill });
            pnlHeaderRight.Controls.AddRange(new Control[] { btnBell, userCard });

            pnlHeader.Controls.Add(lblPageTitle);
            pnlHeader.Controls.Add(lblPageSubtitle);
            pnlHeader.Controls.Add(pnlHeaderRight);

            // 2. Live Toast Notification Banner (ẩn mặc định)
            pnlToastBanner = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = CafeTheme.WarningAmber,
                Visible = false,
                Padding = new Padding(18, 0, 14, 0)
            };

            lblToastIcon = new Label
            {
                Text = "!",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(18, 9),
                Size = new Size(24, 28),
                TextAlign = ContentAlignment.MiddleCenter
            };

            lblToastMessage = new Label
            {
                Text = string.Empty,
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(46, 11),
                AutoSize = true
            };

            btnToastClose = new Label
            {
                Text = "✕",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Dock = DockStyle.Right,
                Width = 34,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnToastClose.Click += (s, e) =>
            {
                _toastAutoHideTimer.Stop();
                pnlToastBanner.Visible = false;
            };

            btnToastAction = new RoundedButton
            {
                Text = "Xem ngay",
                Dock = DockStyle.Right,
                Width = 104,
                BorderRadius = 7,
                NormalColor = Color.FromArgb(45, 0, 0, 0),
                HoverColor = Color.FromArgb(85, 0, 0, 0),
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                ForeColor = Color.White,
                Margin = new Padding(0, 7, 10, 7)
            };
            btnToastAction.Click += (s, e) =>
            {
                _toastAutoHideTimer.Stop();
                pnlToastBanner.Visible = false;
                if (!string.IsNullOrWhiteSpace(_toastTargetModule))
                {
                    SwitchModule(_toastTargetModule);
                }
            };

            var pnlToastActionHost = new Panel
            {
                Dock = DockStyle.Right,
                Width = 114,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 7, 10, 7)
            };
            pnlToastActionHost.Controls.Add(btnToastAction);

            pnlToastBanner.Controls.Add(lblToastMessage);
            pnlToastBanner.Controls.Add(lblToastIcon);
            pnlToastBanner.Controls.Add(pnlToastActionHost);
            pnlToastBanner.Controls.Add(btnToastClose);

            // 3. Content Workspace
            pnlContent = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = CafeTheme.CreamBg,
                Padding = new Padding(16)
            };

            // Thứ tự Add chuẩn để Dock đúng z-order: Fill -> Top (Banner) -> Top (Header)
            pnlMain.Controls.Add(pnlContent);
            pnlMain.Controls.Add(pnlToastBanner);
            pnlMain.Controls.Add(pnlHeader);
        }

        private void BuildNotificationDrawer()
        {
            pnlNotifDrawer = new RoundedPanel
            {
                Size = new Size(390, 440),
                BorderRadius = 12,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1.5f,
                Visible = false
            };

            var pnlTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = Color.Transparent,
                Padding = new Padding(14, 10, 12, 6)
            };
            pnlTop.Paint += (s, e) =>
            {
                using var pen = new Pen(CafeTheme.BorderNormal, 1f);
                e.Graphics.DrawLine(pen, 12, pnlTop.Height - 1, pnlTop.Width - 12, pnlTop.Height - 1);
            };

            var lblTitle = new Label
            {
                Text = "Thông báo vận hành & Kho",
                Font = CafeTheme.FontBodyBold(10.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(14, 12),
                AutoSize = true
            };

            var lnkClear = new LinkLabel
            {
                Text = "Đánh dấu đã đọc",
                Font = CafeTheme.FontSmall(8.5f),
                LinkColor = CafeTheme.CoffeePrimary,
                ActiveLinkColor = CafeTheme.CaramelAccent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Location = new Point(236, 15),
                AutoSize = true
            };
            lnkClear.Click += (s, e) =>
            {
                _unreadNotifCount = 0;
                btnBell.BadgeCount = 0;
                foreach (var n in _notifications) n.IsRead = true;
                RenderNotificationList();
            };

            var lblClose = new Label
            {
                Text = "✕",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(352, 11),
                Size = new Size(26, 26),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            lblClose.Click += (s, e) => pnlNotifDrawer.Visible = false;

            pnlTop.Controls.AddRange(new Control[] { lblTitle, lnkClear, lblClose });

            flpNotifItems = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.Transparent,
                Padding = new Padding(10, 8, 10, 10)
            };

            lblNotifEmpty = new Label
            {
                Text = "Chưa có thông báo mới.\nCác cảnh báo đơn mới, gọi hỗ trợ và tồn kho thấp sẽ hiện tại đây.",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(356, 120),
                Margin = new Padding(4, 40, 4, 0)
            };
            flpNotifItems.Controls.Add(lblNotifEmpty);

            pnlNotifDrawer.Controls.Add(flpNotifItems);
            pnlNotifDrawer.Controls.Add(pnlTop);
        }

        private void PositionNotificationDrawer()
        {
            if (pnlNotifDrawer == null) return;
            pnlNotifDrawer.Location = new Point(
                Math.Max(270, ClientSize.Width - pnlNotifDrawer.Width - 22),
                74);
        }

        private void ToggleNotificationDrawer()
        {
            PositionNotificationDrawer();
            pnlNotifDrawer.Visible = !pnlNotifDrawer.Visible;
            if (pnlNotifDrawer.Visible)
            {
                pnlNotifDrawer.BringToFront();
                _unreadNotifCount = 0;
                btnBell.BadgeCount = 0;
                RenderNotificationList();
            }
        }

        // =====================================================================
        // ĐIỀU HƯỚNG MODULE & CƠ CHẾ CACHE USERCONTROL
        // =====================================================================

        public void SwitchModule(string key)
        {
            if (!_navItems.ContainsKey(key)) return;

            pnlNotifDrawer.Visible = false;
            _activeModuleKey = key;

            foreach (var kvp in _navItems)
            {
                kvp.Value.IsActive = kvp.Key == key;
            }

            if (_moduleMeta.TryGetValue(key, out var meta))
            {
                lblPageTitle.Text = meta.Title;
                lblPageSubtitle.Text = meta.Subtitle;
            }

            if (!_moduleCache.TryGetValue(key, out var control))
            {
                control = CreateModuleControl(key);
                control.Dock = DockStyle.Fill;
                _moduleCache[key] = control;
            }

            pnlContent.SuspendLayout();
            pnlContent.Controls.Clear();
            pnlContent.Controls.Add(control);
            pnlContent.ResumeLayout();
        }

        private UserControl CreateModuleControl(string key)
        {
            return key switch
            {
                // =============================================================
                // NHÓM VẬN HÀNH (Bước 5 — Đã hoàn thiện 3 màn hình)
                // =============================================================
                "tables" => new UcTableMap(),
                "orders" => new UcOrderQueue(),
                "support" => new UcSupportRequests(),

                // =============================================================
                // NHÓM QUẢN TRỊ (Bước 7 — Lưu Kiện Hào gắn 5 module thật tại đây)
                // =============================================================
                "admin_menu" => new UcModulePlaceholder(
                    "Quản trị Thực đơn & Công thức (UC14)",
                    "Không gian giữ chỗ cho module Quản lý Danh mục, Món ăn, Topping và Công thức định lượng. Thành viên Lưu Kiện Hào sẽ thay bằng new UcAdminMenu().",
                    "Bước 7 — Thành viên Lưu Kiện Hào"),

                "admin_inventory" => new UcModulePlaceholder(
                    "Quản lý Kho & Định lượng (UC15)",
                    "Không gian giữ chỗ cho module Quản lý Nguyên liệu tồn kho, cảnh báo mức tối thiểu và Phiếu Nhập/Xuất kho. Thành viên Lưu Kiện Hào sẽ thay bằng new UcAdminInventory().",
                    "Bước 7 — Thành viên Lưu Kiện Hào"),

                "admin_staff" => new UcModulePlaceholder(
                    "Quản lý Nhân sự & Phân quyền (UC16)",
                    "Không gian giữ chỗ cho module Quản lý hồ sơ nhân viên, ca làm việc và khóa/mở tài khoản. Thành viên Lưu Kiện Hào sẽ thay bằng new UcAdminStaff().",
                    "Bước 7 — Thành viên Lưu Kiện Hào"),

                "admin_promo" => new UcModulePlaceholder(
                    "Quản lý Khuyến mãi & Voucher (UC17)",
                    "Không gian giữ chỗ cho module Thiết lập mã khuyến mãi, phần trăm giảm giá và số lượt sử dụng. Thành viên Lưu Kiện Hào sẽ thay bằng new UcAdminPromo().",
                    "Bước 7 — Thành viên Lưu Kiện Hào"),

                "admin_reports" => new UcModulePlaceholder(
                    "Thống kê & Báo cáo Doanh thu (UC18)",
                    "Không gian giữ chỗ cho module KPI doanh thu, biểu đồ cột doanh thu theo ngày và Top món bán chạy (GDI+). Thành viên Lưu Kiện Hào sẽ thay bằng new UcAdminReports().",
                    "Bước 7 — Thành viên Lưu Kiện Hào"),

                _ => new UcModulePlaceholder("Module", "Chức năng đang được khởi tạo.", "Cafe POS")
            };
        }

        // =====================================================================
        // ĐỒNG BỘ BADGE & LẮNG NGHE SỰ KIỆN SIGNALR REAL-TIME
        // =====================================================================

        public async Task RefreshBadgesAsync()
        {
            try
            {
                var pendingOrdersTask = ApiService.GetAsync<List<OrderDto>>(
                    $"api/pos/orders?status={OrderStatus.ChoXacNhan}");
                var pendingSupportsTask = ApiService.GetAsync<List<SupportRequestDto>>(
                    "api/pos/support-requests?status=ChoXuLy");

                await Task.WhenAll(pendingOrdersTask, pendingSupportsTask);

                if (IsDisposed || !IsHandleCreated) return;

                BeginInvoke(() =>
                {
                    if (IsDisposed) return;

                    if (pendingOrdersTask.Result.Success && pendingOrdersTask.Result.Data != null &&
                        _navItems.TryGetValue("orders", out var navOrders))
                    {
                        navOrders.BadgeCount = pendingOrdersTask.Result.Data.Count;
                    }

                    if (pendingSupportsTask.Result.Success && pendingSupportsTask.Result.Data != null &&
                        _navItems.TryGetValue("support", out var navSupport))
                    {
                        navSupport.BadgeCount = pendingSupportsTask.Result.Data.Count;
                    }
                });
            }
            catch
            {
                // Bỏ qua lỗi mạng thoáng qua khi cập nhật badge nền
            }
        }

        private void SubscribeSignalR()
        {
            SignalRService.OnNewOrderReceived += HandleNewOrderReceived;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnSupportRequestReceived += HandleSupportRequestReceived;
            SignalRService.OnLowStockWarning += HandleLowStockWarning;
            SignalRService.OnItemOutOfStock += HandleItemOutOfStock;
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
        }

        private void UnsubscribeSignalR()
        {
            SignalRService.OnNewOrderReceived -= HandleNewOrderReceived;
            SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
            SignalRService.OnSupportRequestReceived -= HandleSupportRequestReceived;
            SignalRService.OnLowStockWarning -= HandleLowStockWarning;
            SignalRService.OnItemOutOfStock -= HandleItemOutOfStock;
            SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _toastAutoHideTimer.Stop();
            _toastAutoHideTimer.Dispose();
            UnsubscribeSignalR();
            base.OnFormClosed(e);
        }

        private void HandleNewOrderReceived(OrderDto order)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                SystemSounds.Beep.Play();

                string tenBan = string.IsNullOrWhiteSpace(order.TenBan) ? $"Bàn {order.MaBan}" : order.TenBan;
                string msg = $"Đơn mới #{order.MaHD} từ {tenBan} — Tổng {order.TongTien:N0}đ ({order.Items.Count} món).";

                AddNotification("Đơn hàng mới chờ duyệt", msg, CafeTheme.InfoBlue, "orders");
                ShowToastBanner(msg, CafeTheme.InfoBlue, "orders", autoHide: true);
                await RefreshBadgesAsync();
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;

                if (evt.TrangThaiDon == OrderStatus.DaHoanThanh)
                {
                    SystemSounds.Asterisk.Play();
                    string msg = string.IsNullOrWhiteSpace(evt.Message)
                        ? $"Đơn #{evt.MaHD} (Bàn {evt.MaBan}) đã pha chế hoàn tất, sẵn sàng phục vụ!"
                        : evt.Message;
                    AddNotification("KDS hoàn thành pha chế", msg, CafeTheme.SuccessGreen, "orders");
                    ShowToastBanner(msg, CafeTheme.SuccessGreen, "orders", autoHide: true);
                }

                await RefreshBadgesAsync();
            });
        }

        private void HandleSupportRequestReceived(SupportRequestDto req)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                SystemSounds.Exclamation.Play();

                string tenBan = string.IsNullOrWhiteSpace(req.TenBan) ? $"Bàn {req.MaBan}" : req.TenBan;
                string msg = $"{tenBan} yêu cầu hỗ trợ: {req.NoiDungYeuCau}";

                AddNotification("Yêu cầu hỗ trợ tại bàn", msg, CafeTheme.WarningAmber, "support");
                ShowToastBanner(msg, CafeTheme.WarningAmber, "support", autoHide: false);
                await RefreshBadgesAsync();
            });
        }

        private void HandleLowStockWarning(JsonElement payload)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                SystemSounds.Exclamation.Play();

                string? message = TryGetJsonString(payload, "message", "Message");
                if (string.IsNullOrWhiteSpace(message))
                {
                    string tenNL = TryGetJsonString(payload, "tenNL", "TenNL") ?? "Nguyên liệu";
                    string dvt = TryGetJsonString(payload, "donViTinh", "DonViTinh") ?? string.Empty;
                    decimal? ton = TryGetJsonDecimal(payload, "soLuongTon", "SoLuongTon");
                    decimal? min = TryGetJsonDecimal(payload, "mucToiThieu", "MucToiThieu");
                    message = ton.HasValue
                        ? $"{tenNL} chỉ còn {ton.Value:0.##} {dvt} (ngưỡng tối thiểu {(min ?? 0m):0.##} {dvt})."
                        : $"Cảnh báo tồn kho thấp: {tenNL} đã chạm ngưỡng tối thiểu!";
                }

                string? target = _isAdmin ? "admin_inventory" : null;
                AddNotification("Cảnh báo tồn kho thấp", message, CafeTheme.DangerRed, target);
                ShowToastBanner(message, CafeTheme.DangerRed, target, autoHide: false);
            });
        }

        private void HandleItemOutOfStock(ItemOutOfStockEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                SystemSounds.Exclamation.Play();

                var el = JsonSerializer.SerializeToElement(evt);
                string message = TryGetJsonString(el, "message", "Message")
                    ?? $"Quầy pha chế vừa báo hết món: {TryGetJsonString(el, "tenMon", "TenMon") ?? "một món trong thực đơn"}.";

                string? target = _isAdmin ? "admin_menu" : "orders";
                AddNotification("KDS báo hết món", message, CafeTheme.DangerRed, target);
                ShowToastBanner(message, CafeTheme.DangerRed, target, autoHide: false);
            });
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                SystemSounds.Asterisk.Play();

                var el = JsonSerializer.SerializeToElement(evt);
                string message = TryGetJsonString(el, "message", "Message")
                    ?? "Thanh toán hóa đơn thành công, sơ đồ bàn đã được cập nhật.";

                AddNotification("Thanh toán thành công", message, CafeTheme.SuccessGreen, "tables");
                ShowToastBanner(message, CafeTheme.SuccessGreen, "tables", autoHide: true);
                await RefreshBadgesAsync();
            });
        }

        private void ShowToastBanner(string message, Color bgColor, string? targetModule, bool autoHide)
        {
            _toastAutoHideTimer.Stop();
            pnlToastBanner.BackColor = bgColor;
            lblToastMessage.Text = message;
            _toastTargetModule = targetModule;
            btnToastAction.Visible = !string.IsNullOrWhiteSpace(targetModule) && _navItems.ContainsKey(targetModule);
            pnlToastBanner.Visible = true;

            if (autoHide)
            {
                _toastAutoHideTimer.Start();
            }
        }

        private void AddNotification(string title, string message, Color accent, string? targetModule)
        {
            _notifications.Insert(0, new ManagerNotificationItem
            {
                Title = title,
                Message = message,
                Time = DateTime.Now,
                AccentColor = accent,
                TargetModule = targetModule,
                IsRead = pnlNotifDrawer.Visible
            });

            if (_notifications.Count > 30)
            {
                _notifications.RemoveAt(_notifications.Count - 1);
            }

            if (!pnlNotifDrawer.Visible)
            {
                _unreadNotifCount++;
                btnBell.BadgeCount = _unreadNotifCount;
            }
            else
            {
                RenderNotificationList();
            }
        }

        private void RenderNotificationList()
        {
            flpNotifItems.SuspendLayout();
            flpNotifItems.Controls.Clear();

            if (_notifications.Count == 0)
            {
                flpNotifItems.Controls.Add(lblNotifEmpty);
                flpNotifItems.ResumeLayout();
                return;
            }

            foreach (var item in _notifications)
            {
                var card = new RoundedPanel
                {
                    Size = new Size(354, 72),
                    BorderRadius = 8,
                    FillColor = item.IsRead ? CafeTheme.SurfaceWhite : CafeTheme.CreamBg,
                    BorderColor = item.IsRead ? CafeTheme.BorderNormal : item.AccentColor,
                    BorderThickness = 1f,
                    Margin = new Padding(2, 3, 2, 5),
                    Cursor = !string.IsNullOrWhiteSpace(item.TargetModule) ? Cursors.Hand : Cursors.Default
                };

                var bar = new Panel
                {
                    Location = new Point(1, 10),
                    Size = new Size(4, 52),
                    BackColor = item.AccentColor
                };

                var lblT = new Label
                {
                    Text = item.Title,
                    Font = CafeTheme.FontBodyBold(9f),
                    ForeColor = CafeTheme.TextPrimary,
                    BackColor = Color.Transparent,
                    Location = new Point(14, 7),
                    Size = new Size(255, 19),
                    AutoEllipsis = true
                };

                var lblTime = new Label
                {
                    Text = item.Time.ToString("HH:mm:ss"),
                    Font = CafeTheme.FontSmall(8f),
                    ForeColor = CafeTheme.TextSecondary,
                    BackColor = Color.Transparent,
                    Location = new Point(272, 8),
                    Size = new Size(72, 18),
                    TextAlign = ContentAlignment.MiddleRight
                };

                var lblMsg = new Label
                {
                    Text = item.Message,
                    Font = CafeTheme.FontSmall(8.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    BackColor = Color.Transparent,
                    Location = new Point(14, 28),
                    Size = new Size(328, 36),
                    AutoEllipsis = true
                };

                if (!string.IsNullOrWhiteSpace(item.TargetModule) && _navItems.ContainsKey(item.TargetModule))
                {
                    EventHandler click = (s, e) => SwitchModule(item.TargetModule);
                    card.Click += click;
                    lblT.Click += click;
                    lblMsg.Click += click;
                }

                card.Controls.AddRange(new Control[] { bar, lblT, lblTime, lblMsg });
                flpNotifItems.Controls.Add(card);
            }

            flpNotifItems.ResumeLayout();
        }

        private static string? TryGetJsonString(JsonElement el, params string[] propertyNames)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            foreach (var name in propertyNames)
            {
                if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
                {
                    return prop.GetString();
                }
            }
            return null;
        }

        private static decimal? TryGetJsonDecimal(JsonElement el, params string[] propertyNames)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            foreach (var name in propertyNames)
            {
                if (el.TryGetProperty(name, out var prop))
                {
                    if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var dec))
                        return dec;
                    if (prop.ValueKind == JsonValueKind.String && decimal.TryParse(prop.GetString(), out var parsed))
                        return parsed;
                }
            }
            return null;
        }

        // =====================================================================
        // NESTED UI CONTROLS (KHÔNG TẠO .Designer.cs, DPI-SAFE)
        // =====================================================================

        private sealed class ManagerNotificationItem
        {
            public string Title { get; set; } = string.Empty;
            public string Message { get; set; } = string.Empty;
            public DateTime Time { get; set; }
            public Color AccentColor { get; set; }
            public string? TargetModule { get; set; }
            public bool IsRead { get; set; }
        }

        private sealed class SidebarNavItem : Control
        {
            public string ModuleKey { get; }
            private readonly string _glyph;
            private bool _isActive;
            private bool _isHovered;
            private int _badgeCount;

            public bool IsActive
            {
                get => _isActive;
                set { _isActive = value; Invalidate(); }
            }

            public int BadgeCount
            {
                get => _badgeCount;
                set { _badgeCount = Math.Max(0, value); Invalidate(); }
            }

            public SidebarNavItem(string key, string text, string glyph)
            {
                ModuleKey = key;
                Text = text;
                _glyph = glyph;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
                Font = CafeTheme.FontBodyBold(9.5f);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                _isHovered = true;
                Invalidate();
                base.OnMouseEnter(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                _isHovered = false;
                Invalidate();
                base.OnMouseLeave(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                var rect = new Rectangle(0, 0, Width - 1, Height - 1);
                if (_isActive || _isHovered)
                {
                    using var path = CafeTheme.CreateRoundedPath(rect, 9);
                    using var brush = new SolidBrush(_isActive
                        ? Color.FromArgb(92, 60, 44)
                        : Color.FromArgb(62, 42, 33));
                    g.FillPath(brush, path);
                }

                if (_isActive)
                {
                    using var accent = new SolidBrush(CafeTheme.CaramelAccent);
                    g.FillRectangle(accent, 3, 10, 4, Height - 20);
                }

                Color glyphColor = _isActive ? CafeTheme.CaramelAccent : Color.FromArgb(196, 178, 165);
                var glyphRect = new Rectangle(14, 0, 22, Height);
                TextRenderer.DrawText(g, _glyph, Font, glyphRect, glyphColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                int rightReserve = _badgeCount > 0 ? 44 : 10;
                var textRect = new Rectangle(40, 0, Width - 40 - rightReserve, Height);
                Color textColor = _isActive ? Color.White : Color.FromArgb(228, 215, 204);
                TextRenderer.DrawText(g, Text, Font, textRect, textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                if (_badgeCount > 0)
                {
                    string badgeText = _badgeCount > 99 ? "99+" : _badgeCount.ToString();
                    var badgeRect = new Rectangle(Width - 36, (Height - 22) / 2, 28, 22);
                    using var badgePath = CafeTheme.CreateRoundedPath(badgeRect, 11);
                    using var badgeBrush = new SolidBrush(CafeTheme.DangerRed);
                    g.FillPath(badgeBrush, badgePath);

                    using var badgeFont = new Font("Segoe UI", 8f, FontStyle.Bold);
                    TextRenderer.DrawText(g, badgeText, badgeFont, badgeRect, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }

        private sealed class NotificationBellButton : Control
        {
            private bool _isHovered;
            private int _badgeCount;

            public int BadgeCount
            {
                get => _badgeCount;
                set { _badgeCount = Math.Max(0, value); Invalidate(); }
            }

            public NotificationBellButton()
            {
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
                Font = CafeTheme.FontBodyBold(9.2f);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                _isHovered = true;
                Invalidate();
                base.OnMouseEnter(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                _isHovered = false;
                Invalidate();
                base.OnMouseLeave(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                var rect = new Rectangle(0, 0, Width - 1, Height - 1);
                using var path = CafeTheme.CreateRoundedPath(rect, 10);
                using var fill = new SolidBrush(_isHovered ? CafeTheme.SoftInputBg : CafeTheme.CreamBg);
                using var border = new Pen(_badgeCount > 0 ? CafeTheme.DangerRed : CafeTheme.BorderNormal, 1.2f);
                g.FillPath(fill, path);
                g.DrawPath(border, path);

                var textRect = new Rectangle(12, 0, _badgeCount > 0 ? Width - 44 : Width - 24, Height);
                TextRenderer.DrawText(g, "🔔 Thông báo", Font, textRect, CafeTheme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                if (_badgeCount > 0)
                {
                    string txt = _badgeCount > 99 ? "99+" : _badgeCount.ToString();
                    var badgeRect = new Rectangle(Width - 34, (Height - 22) / 2, 26, 22);
                    using var bPath = CafeTheme.CreateRoundedPath(badgeRect, 11);
                    using var bBrush = new SolidBrush(CafeTheme.DangerRed);
                    g.FillPath(bBrush, bPath);

                    using var bFont = new Font("Segoe UI", 8f, FontStyle.Bold);
                    TextRenderer.DrawText(g, txt, bFont, badgeRect, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }
    }

    /// <summary>
    /// UserControl giữ chỗ lịch sự theo CafeTheme dành cho các module đang chờ tích hợp (Bước 5 Chặng 5-6 và Bước 7 của Lưu Kiện Hào).
    /// </summary>
    public class UcModulePlaceholder : UserControl
    {
        public UcModulePlaceholder(string title, string description, string ownerBadge)
        {
            DoubleBuffered = true;
            BackColor = CafeTheme.CreamBg;

            var card = new RoundedPanel
            {
                Size = new Size(640, 260),
                BorderRadius = 16,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1.2f
            };

            var lblBadge = new Label
            {
                Text = ownerBadge.ToUpperInvariant(),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = CafeTheme.CoffeePrimary,
                BackColor = Color.FromArgb(248, 238, 228),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(36, 34),
                Size = new Size(260, 28)
            };

            var lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(34, 76),
                Size = new Size(570, 36)
            };

            var lblDesc = new Label
            {
                Text = description,
                Font = CafeTheme.FontBody(10f),
                ForeColor = CafeTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(36, 122),
                Size = new Size(568, 96)
            };

            card.Controls.AddRange(new Control[] { lblBadge, lblTitle, lblDesc });
            Controls.Add(card);

            Resize += (s, e) =>
            {
                card.Location = new Point(
                    Math.Max(12, (Width - card.Width) / 2),
                    Math.Max(12, (Height - card.Height) / 2));
            };
        }
    }
}