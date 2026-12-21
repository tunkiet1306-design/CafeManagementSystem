using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Collections.Concurrent;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmCustomerMain : Form
    {
        private static readonly Font CatBadgeFont = new("Segoe UI Semibold", 8f, FontStyle.Bold);
        private static readonly Font StepQtyBtnFont = new("Segoe UI", 11f, FontStyle.Bold);
        private static readonly Font OrderStatusFont = new("Segoe UI Semibold", 8.8f, FontStyle.Bold);
        private static readonly Font BannerCloseFont = new("Segoe UI", 10f, FontStyle.Bold);
        private static readonly HttpClient _menuImgHttp = new() { Timeout = TimeSpan.FromSeconds(6) };
        private static readonly ConcurrentDictionary<string, byte[]?> _menuImgByteCache = new(StringComparer.OrdinalIgnoreCase);

        private RoundedButton btnTabMenu = null!, btnTabTrack = null!;
        private Panel pnlMenuView = null!, pnlTrackView = null!;
        private Panel pnlAlertBanner = null!;
        private Label lblAlertBanner = null!;
        private Label btnDismissBanner = null!;

        // Tab Thực đơn & Giỏ hàng
        private FlowLayoutPanel flpCategories = null!;
        private FlowLayoutPanel flpMenuItems = null!;
        private FlowLayoutPanel flpCart = null!;
        private TextBox txtSearch = null!;
        private Label lblCartTitle = null!, lblCartTotal = null!, lblCartCount = null!, lblCartEta = null!;
        private RoundedButton btnPlaceOrder = null!;

        // Tab Theo dõi đơn
        private FlowLayoutPanel flpOrders = null!;
        private Label lblOrderSummary = null!;
        private Label lblUserSub = null!;
        private PillBadge badgeConn = null!;
        private NotificationBellButton btnNotif = null!;
        private NotificationListDrawer pnlNotifDrawer = null!;

        private List<CategoryDto> _categories = new();
        private List<MenuItemDto> _allMenu = new();
        private List<ToppingDto> _toppings = new();
        private readonly List<CartLineItem> _cart = new();
        private int _selectedCategoryId = 0;
        private bool _isInPaymentDialog = false;
        private bool _isClosing = false;

        private readonly bool _startOnTrackingTab;
        private readonly bool _isTakeaway;

        public bool ReturnToTableSelection { get; private set; }

        public FrmCustomerMain(bool startOnTrackingTab = false, bool isTakeaway = false)
        {
            _startOnTrackingTab = startOnTrackingTab;
            _isTakeaway = isTakeaway;
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await InitializeDataAsync();
            Shown += (s, e) =>
            {
                if (!IsDisposed)
                {
                    Activate();
                    BringToFront();
                }
            };
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnMenuRefreshed += HandleMenuRefreshed;
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
            SignalRService.OnConnectionStateChanged += HandleConnectionChanged;
            SignalRService.OnTableSessionEnded += HandleTableSessionEnded;
            SignalRService.OnTableTransferred += HandleTableTransferred;
            SignalRService.OnItemOutOfStock += HandleItemOutOfStock;
            SignalRService.OnSupportRequestResolved += HandleSupportResolved;
            NotificationService.OnNotificationsChanged += HandleNotificationsChanged;
            FormClosing += (s, e) => _isClosing = true;
            FormClosed += (s, e) =>
            {
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
                SignalRService.OnMenuRefreshed -= HandleMenuRefreshed;
                SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
                SignalRService.OnConnectionStateChanged -= HandleConnectionChanged;
                SignalRService.OnTableSessionEnded -= HandleTableSessionEnded;
                SignalRService.OnTableTransferred -= HandleTableTransferred;
                SignalRService.OnItemOutOfStock -= HandleItemOutOfStock;
                SignalRService.OnSupportRequestResolved -= HandleSupportResolved;
                NotificationService.OnNotificationsChanged -= HandleNotificationsChanged;
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            string placeTitle = _isTakeaway ? "Mang về" : (AppSession.CurrentTableName ?? "Bàn");
            Text = _isTakeaway
                ? "Đặt món Mang về — The UIT Coffee"
                : $"Đặt món tại bàn — {placeTitle} | The UIT Coffee";
            ClientSize = new Size(1240, 740);
            MinimumSize = new Size(1060, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // ================= 1. TOP HEADER BAR =================
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };

            var lblBrand = new Label
            {
                Text = "THE UIT COFFEE",
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(22, 12),
                AutoSize = true
            };

            lblUserSub = new Label
            {
                Text = _isTakeaway
                    ? $"MUA MANG VỀ  •  {user.FullName} ({user.DiemTichLuy} điểm • {user.HangThanhVien ?? "Thành viên"})"
                    : $"{AppSession.CurrentTableName}  •  {user.FullName} ({user.DiemTichLuy} điểm • {user.HangThanhVien ?? "Thành viên"})",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 40),
                AutoSize = true
            };

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 670,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 17, 20, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Size = new Size(100, 38),
                Margin = new Padding(8, 0, 0, 0)
            };
            btnLogout.ApplyHeaderGhostStyle(isDanger: true);
            btnLogout.Click += BtnLogout_Click;

            var btnLeaveTable = new RoundedButton
            {
                Text = _isTakeaway ? "Chọn bàn" : "Đổi bàn",
                Size = new Size(92, 38),
                Margin = new Padding(8, 0, 0, 0)
            };
            btnLeaveTable.ApplyHeaderGhostStyle();
            btnLeaveTable.Click += BtnLeaveTable_Click;

            var btnPay = new RoundedButton
            {
                Text = "Thanh toán",
                Size = new Size(118, 38),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.CaramelAccent,
                HoverColor = Color.FromArgb(222, 155, 102),
                ForeColor = CafeTheme.EspressoDark,
                Font = CafeTheme.FontBodyBold(9.5f),
                Visible = !_isTakeaway
            };
            btnPay.Click += BtnRequestPayment_Click;

            var btnSupport = new RoundedButton
            {
                Text = "Gọi phục vụ",
                Size = new Size(118, 38),
                Margin = new Padding(8, 0, 0, 0),
                Visible = !_isTakeaway
            };
            btnSupport.ApplyHeaderGhostStyle();
            btnSupport.Click += (s, e) =>
            {
                using var dlg = new FrmSupportDialog();
                dlg.ShowDialog(this);
            };

            btnNotif = new NotificationBellButton("Thông báo")
            {
                Size = new Size(140, 38),
                Margin = new Padding(0),
                UnreadCount = NotificationService.UnreadCount
            };
            btnNotif.Click += (s, e) => ToggleNotificationDrawer();

            var rightBtns = new List<Control> { btnLogout, btnLeaveTable };
            if (!_isTakeaway)
            {
                rightBtns.Add(btnPay);
                rightBtns.Add(btnSupport);
            }
            rightBtns.Add(btnNotif);
            hdrRight.Controls.AddRange(rightBtns.ToArray());
            header.Controls.AddRange(new Control[] { lblBrand, lblUserSub, hdrRight });

            // ================= 2. TAB NAVIGATION BAR =================
            var tabBar = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.White };
            tabBar.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, tabBar.Height - 1, tabBar.Width, tabBar.Height - 1);
            };

            btnTabMenu = new RoundedButton
            {
                Text = "1. Thực đơn & Đặt món",
                Location = new Point(22, 8),
                Size = new Size(210, 38),
                BorderRadius = 9
            };
            btnTabMenu.Click += (s, e) => SwitchTab(true);

            btnTabTrack = new RoundedButton
            {
                Text = "2. Theo dõi trạng thái đơn",
                Location = new Point(244, 8),
                Size = new Size(235, 38),
                BorderRadius = 9
            };
            btnTabTrack.Click += async (s, e) =>
            {
                SwitchTab(false);
                await LoadMyOrdersAsync();
            };

            badgeConn = new PillBadge
            {
                Text = SignalRService.IsConnected ? "● Đang trực tuyến" : "● Mất kết nối",
                Size = new Size(138, 28),
                Dock = DockStyle.Right,
                Margin = new Padding(0, 13, 22, 13)
            };
            badgeConn.ApplyTone(SignalRService.IsConnected ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Warning);
            var connHost = new Panel { Dock = DockStyle.Right, Width = 164, Padding = new Padding(0, 13, 22, 13), BackColor = Color.Transparent };
            connHost.Controls.Add(badgeConn);

            tabBar.Controls.AddRange(new Control[] { btnTabMenu, btnTabTrack, connHost });

            // ================= 2B. INLINE ALERT BANNER =================
            pnlAlertBanner = new Panel
            {
                Dock = DockStyle.Top,
                Height = 40,
                BackColor = Color.FromArgb(254, 243, 199),
                Padding = new Padding(22, 0, 14, 0),
                Visible = false
            };
            pnlAlertBanner.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.WarningAmber);
                e.Graphics.DrawLine(p, 0, pnlAlertBanner.Height - 1, pnlAlertBanner.Width, pnlAlertBanner.Height - 1);
            };
            btnDismissBanner = new Label
            {
                Text = "✕",
                Dock = DockStyle.Right,
                Width = 32,
                Font = BannerCloseFont,
                ForeColor = CafeTheme.DangerRed,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnDismissBanner.Click += (s, e) => pnlAlertBanner.Visible = false;
            lblAlertBanner = new Label
            {
                Dock = DockStyle.Fill,
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.DangerRed,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            pnlAlertBanner.Controls.Add(lblAlertBanner);
            pnlAlertBanner.Controls.Add(btnDismissBanner);

            // ================= 3. VIEW 1: THỰC ĐƠN + GIỎ HÀNG =================
            pnlMenuView = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

            // Cột phải: Giỏ hàng
            var pnlCartHost = new Panel { Dock = DockStyle.Right, Width = 370, Padding = new Padding(10, 16, 18, 16), BackColor = CafeTheme.CreamBg };
            var cartCard = new RoundedPanel { Dock = DockStyle.Fill, BorderRadius = 14, FillColor = Color.White, BorderColor = CafeTheme.BorderNormal };

            var cartHeader = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.Transparent };
            lblCartTitle = new Label
            {
                Text = _isTakeaway ? "GIỎ HÀNG (MANG VỀ)" : $"GIỎ HÀNG ({AppSession.CurrentTableName})",
                Font = CafeTheme.FontSubHeading(11.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, 15),
                AutoSize = true
            };
            cartHeader.Controls.Add(lblCartTitle);
            lblCartCount = new Label
            {
                Text = "0 món",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Dock = DockStyle.Right,
                Width = 110,
                Padding = new Padding(0, 0, 14, 0)
            };
            cartHeader.Controls.Add(lblCartCount);

            var cartFooter = new Panel { Dock = DockStyle.Bottom, Height = 132, BackColor = Color.Transparent, Padding = new Padding(14, 10, 14, 14) };
            cartFooter.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 12, 1, cartFooter.Width - 12, 1);
            };
            lblCartTotal = new Label
            {
                Text = "Tổng cộng: 0 đ",
                Font = CafeTheme.FontHeading(13f),
                ForeColor = CafeTheme.CoffeePrimary,
                Dock = DockStyle.Top,
                Height = 32,
                TextAlign = ContentAlignment.MiddleLeft
            };
            lblCartEta = new Label
            {
                Text = "Thời gian dự kiến: —",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.InfoBlue,
                Dock = DockStyle.Top,
                Height = 22,
                TextAlign = ContentAlignment.MiddleLeft
            };
            btnPlaceOrder = new RoundedButton
            {
                Text = "GỬI ĐƠN ĐẶT MÓN",
                Dock = DockStyle.Bottom,
                Height = 46,
                BorderRadius = 10,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
            };
            btnPlaceOrder.Click += BtnPlaceOrder_Click;
            cartFooter.Controls.Add(btnPlaceOrder);
            cartFooter.Controls.Add(lblCartEta);
            cartFooter.Controls.Add(lblCartTotal);

            flpCart = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(10, 4, 10, 4),
                BackColor = Color.White
            };
            flpCart.SizeChanged += (s, e) =>
            {
                if (IsHandleCreated && _cart.Count > 0) RenderCart();
            };

            cartCard.Controls.Add(flpCart);
            cartCard.Controls.Add(cartFooter);
            cartCard.Controls.Add(cartHeader);
            pnlCartHost.Controls.Add(cartCard);

            // Cột trái: Bộ lọc + Danh sách thẻ món
            var pnlMenuLeft = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 16, 8, 16), BackColor = CafeTheme.CreamBg };

            var filterBar = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Color.Transparent };

            var searchBox = new RoundedPanel
            {
                Location = new Point(0, 0),
                Size = new Size(360, 40),
                BorderRadius = 10,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            txtSearch = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = CafeTheme.FontBody(10f),
                PlaceholderText = "Tìm kiếm tên đồ uống, bánh ngọt...",
                Location = new Point(14, 10),
                Width = 330
            };
            txtSearch.TextChanged += (s, e) => RenderMenuItems();
            searchBox.Controls.Add(txtSearch);

            flpCategories = new FlowLayoutPanel
            {
                Location = new Point(0, 48),
                Size = new Size(820, 46),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent,
                AutoScroll = true,
                WrapContents = false
            };

            filterBar.Controls.AddRange(new Control[] { searchBox, flpCategories });

            flpMenuItems = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = CafeTheme.CreamBg,
                Padding = new Padding(0, 6, 0, 10)
            };

            pnlMenuLeft.Controls.Add(flpMenuItems);
            pnlMenuLeft.Controls.Add(filterBar);

            pnlMenuView.Controls.Add(pnlMenuLeft);
            pnlMenuView.Controls.Add(pnlCartHost);

            // ================= 4. VIEW 2: THEO DÕI TRẠNG THÁI ĐƠN =================
            pnlTrackView = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg, Padding = new Padding(22, 16, 22, 16), Visible = false };

            var trackTop = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.Transparent };
            lblOrderSummary = new Label
            {
                Text = _isTakeaway
                    ? "Danh sách đơn hàng Mang về của bạn (cập nhật thời gian thực qua SignalR)"
                    : "Danh sách đơn hàng của bàn hiện tại (cập nhật thời gian thực qua SignalR)",
                Font = CafeTheme.FontSubHeading(11f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 8),
                AutoSize = true
            };
            var btnRefreshTrack = new RoundedButton
            {
                Text = "Tải lại đơn",
                Dock = DockStyle.Right,
                Width = 118,
                Margin = new Padding(0, 4, 0, 6),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover
            };
            btnRefreshTrack.Click += async (s, e) => await LoadMyOrdersAsync();
            trackTop.Padding = new Padding(0, 4, 0, 6);
            trackTop.Controls.Add(btnRefreshTrack);
            trackTop.Controls.Add(lblOrderSummary);

            flpOrders = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = CafeTheme.CreamBg
            };

            pnlTrackView.Controls.Add(flpOrders);
            pnlTrackView.Controls.Add(trackTop);

            pnlNotifDrawer = new NotificationListDrawer(tab =>
            {
                if (tab == "track")
                {
                    SwitchTab(false);
                    _ = LoadMyOrdersAsync();
                }
            }, anchorToggle: btnNotif);
            pnlNotifDrawer.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            // Gắn các vùng vào Form
            Controls.Add(pnlMenuView);
            Controls.Add(pnlTrackView);
            Controls.Add(pnlAlertBanner);
            Controls.Add(tabBar);
            Controls.Add(header);
            Controls.Add(pnlNotifDrawer);
            pnlNotifDrawer.BringToFront();

            Resize += (s, e) => PositionNotifDrawer();
            PositionNotifDrawer();

            SwitchTab(!_startOnTrackingTab);
            RenderCart();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void SwitchTab(bool showMenu)
        {
            pnlMenuView.Visible = showMenu;
            pnlTrackView.Visible = !showMenu;

            btnTabMenu.NormalColor = showMenu ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg;
            btnTabMenu.HoverColor = showMenu ? CafeTheme.CoffeeHover : CafeTheme.BorderNormal;
            btnTabMenu.ForeColor = showMenu ? Color.White : CafeTheme.TextPrimary;

            btnTabTrack.NormalColor = !showMenu ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg;
            btnTabTrack.HoverColor = !showMenu ? CafeTheme.CoffeeHover : CafeTheme.BorderNormal;
            btnTabTrack.ForeColor = !showMenu ? Color.White : CafeTheme.TextPrimary;

            btnTabMenu.Invalidate();
            btnTabTrack.Invalidate();
        }

        private async Task InitializeDataAsync()
        {
            var catRes = await ApiService.GetAsync<List<CategoryDto>>("api/menu/categories");
            var menuRes = await ApiService.GetAsync<List<MenuItemDto>>("api/menu/items");
            var topRes = await ApiService.GetAsync<List<ToppingDto>>("api/menu/toppings");
            if (IsDisposed || !IsHandleCreated || _isClosing) return;

            if (catRes.Success && catRes.Data != null) _categories = catRes.Data;
            if (menuRes.Success && menuRes.Data != null) _allMenu = menuRes.Data;
            if (topRes.Success && topRes.Data != null) _toppings = topRes.Data;

            RenderCategories();
            RenderMenuItems();
            await LoadMyOrdersAsync();
        }

        private static void ClearControlsWithDispose(Control.ControlCollection controls)
        {
            while (controls.Count > 0)
            {
                var c = controls[0];
                controls.RemoveAt(0);
                c.Dispose();
            }
        }

        private void ShowAlertBanner(string message, bool isUrgent = false)
        {
            if (IsDisposed || pnlAlertBanner == null || pnlAlertBanner.IsDisposed) return;
            lblAlertBanner.Text = message;
            pnlAlertBanner.BackColor = isUrgent ? Color.FromArgb(254, 226, 226) : Color.FromArgb(254, 243, 199);
            lblAlertBanner.ForeColor = isUrgent ? CafeTheme.DangerRed : Color.FromArgb(146, 64, 14);
            btnDismissBanner.ForeColor = lblAlertBanner.ForeColor;
            pnlAlertBanner.Visible = true;
        }

        private void RenderCategories()
        {
            ClearControlsWithDispose(flpCategories.Controls);
            flpCategories.Controls.Add(CreateCatButton(0, "Tất cả"));
            foreach (var c in _categories)
                flpCategories.Controls.Add(CreateCatButton(c.MaDM, c.TenDM));
        }

        private RoundedButton CreateCatButton(int id, string name)
        {
            bool active = _selectedCategoryId == id;
            var font = CafeTheme.FontBodyBold(9.2f);
            int textW = TextRenderer.MeasureText(name, font).Width;
            int btnW = Math.Max(CafeTheme.Scale(this, 88), textW + CafeTheme.Scale(this, 32));
            int btnH = CafeTheme.Scale(this, 34);

            var btn = new RoundedButton
            {
                Text = name,
                Size = new Size(btnW, btnH),
                Margin = new Padding(0, 0, CafeTheme.Scale(this, 8), 0),
                BorderRadius = btnH / 2,
                NormalColor = active ? CafeTheme.EspressoDark : Color.White,
                HoverColor = active ? CafeTheme.EspressoMid : CafeTheme.BorderNormal,
                ForeColor = active ? Color.White : CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = active ? 0f : 1f,
                Font = font
            };
            btn.Click += (s, e) =>
            {
                _selectedCategoryId = id;
                RenderCategories();
                RenderMenuItems();
            };
            return btn;
        }

        private void RenderMenuItems()
        {
            flpMenuItems.SuspendLayout();
            ClearControlsWithDispose(flpMenuItems.Controls);

            string kw = txtSearch.Text.Trim();
            var filtered = _allMenu.Where(m =>
                (_selectedCategoryId == 0 || m.MaDM == _selectedCategoryId) &&
                (string.IsNullOrEmpty(kw) || m.TenMon.Contains(kw, StringComparison.OrdinalIgnoreCase))
            ).ToList();

            if (filtered.Count == 0)
            {
                flpMenuItems.Controls.Add(new Label
                {
                    Text = "Không tìm thấy món phù hợp với từ khóa.",
                    Font = CafeTheme.FontBody(10.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Padding = new Padding(10, 20, 10, 10)
                });
            }
            else
            {
                foreach (var item in filtered)
                    flpMenuItems.Controls.Add(CreateMenuCard(item));
            }

            flpMenuItems.ResumeLayout();
        }

        private Panel CreateMenuCard(MenuItemDto item)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            CafeTheme.SemanticTone catTone = item.TenDM switch
            {
                var d when d.Contains("Cà phê", StringComparison.OrdinalIgnoreCase) => CafeTheme.SemanticTone.Coffee,
                var d when d.Contains("Trà sữa", StringComparison.OrdinalIgnoreCase) => CafeTheme.SemanticTone.Warning,
                var d when d.Contains("Trà trái cây", StringComparison.OrdinalIgnoreCase) => CafeTheme.SemanticTone.Success,
                var d when d.Contains("Đá xay", StringComparison.OrdinalIgnoreCase) => CafeTheme.SemanticTone.Info,
                _ => CafeTheme.SemanticTone.Warning
            };

            int cardW = S(214);
            int thumbH = S(104);
            int cardH = S(254);
            int pad = S(12);

            var card = new RoundedPanel
            {
                Size = new Size(cardW, cardH),
                Margin = new Padding(0, 0, S(14), S(14)),
                BorderRadius = S(14),
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1.1f
            };

            // Khung ảnh món phía trên (tải từ URL / file cục bộ / Server static; nếu chưa có file ảnh thì vẽ artwork minh họa theo danh mục)
            var picThumb = new MenuThumbnailBox(item.TenDM, item.TenMon, S(12))
            {
                Location = new Point(S(2), S(2)),
                Size = new Size(cardW - S(4), thumbH),
                BackColor = CafeTheme.CreamBg
            };

            if (!string.IsNullOrWhiteSpace(item.HinhAnh))
            {
                _ = LoadMenuThumbnailAsync(picThumb, item.HinhAnh);
            }

            int pillW = Math.Min(cardW - pad * 2, Math.Max(S(78), TextRenderer.MeasureText(item.TenDM, CatBadgeFont).Width + S(18)));
            var badgeCat = new PillBadge
            {
                Text = item.TenDM,
                Font = CatBadgeFont,
                Location = new Point(S(8), S(8)),
                Size = new Size(pillW, S(22)),
                BorderRadius = S(11)
            };
            badgeCat.ApplyTone(catTone);
            picThumb.Controls.Add(badgeCat);

            var lblName = new Label
            {
                Text = item.TenMon,
                Font = CafeTheme.FontSubHeading(10.2f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(pad, thumbH + S(10)),
                Size = new Size(cardW - pad * 2, S(46)),
                AutoEllipsis = true
            };

            var divider = new Panel
            {
                Location = new Point(pad, cardH - S(58)),
                Size = new Size(cardW - pad * 2, 1),
                BackColor = Color.FromArgb(242, 236, 230)
            };

            var lblPrice = new Label
            {
                Text = $"{item.DonGia:N0} đ",
                Font = CafeTheme.FontHeading(11.6f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(pad, cardH - S(46)),
                Size = new Size(S(98), S(34)),
                TextAlign = ContentAlignment.MiddleLeft
            };

            var btnChoose = new RoundedButton
            {
                Text = item.TenDM.Contains("Bánh", StringComparison.OrdinalIgnoreCase) ? "+ Chọn" : "+ Chọn món",
                Location = new Point(cardW - pad - S(88), cardH - S(46)),
                Size = new Size(S(88), S(34)),
                BorderRadius = S(9),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btnChoose.Click += (s, e) =>
            {
                using var dlg = new FrmCustomizeItem(item, _toppings);
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.ResultItem != null)
                {
                    _cart.Add(dlg.ResultItem);
                    RenderCart();
                }
            };

            card.Controls.AddRange(new Control[] { picThumb, lblName, divider, lblPrice, btnChoose });
            return card;
        }

        private async Task LoadMenuThumbnailAsync(MenuThumbnailBox target, string hinhAnh)
        {
            try
            {
                string key = hinhAnh.Trim();
                byte[]? bytes;
                if (!_menuImgByteCache.TryGetValue(key, out bytes))
                {
                    bytes = await ResolveMenuImageBytesAsync(key);
                    _menuImgByteCache[key] = bytes;
                }

                if (bytes == null || bytes.Length == 0 || target.IsDisposed || IsDisposed)
                    return;

                Bitmap? bmp = null;
                try
                {
                    using var ms = new MemoryStream(bytes);
                    using var raw = Image.FromStream(ms);
                    bmp = new Bitmap(raw);
                }
                catch
                {
                    bmp?.Dispose();
                    return;
                }

                if (target.IsDisposed || IsDisposed || !IsHandleCreated)
                {
                    bmp.Dispose();
                    return;
                }

                BeginInvoke(() =>
                {
                    if (target.IsDisposed || IsDisposed)
                    {
                        bmp.Dispose();
                        return;
                    }
                    target.SetPhoto(bmp);
                });
            }
            catch { }
        }

        private static async Task<byte[]?> ResolveMenuImageBytesAsync(string hinhAnh)
        {
            // 1. URL trực tiếp (http/https)
            if (Uri.TryCreate(hinhAnh, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                try { return await _menuImgHttp.GetByteArrayAsync(uri); }
                catch { return null; }
            }

            // 2. Đường dẫn tệp cục bộ hoặc trong thư mục Images của ứng dụng
            string baseDir = AppContext.BaseDirectory;
            string[] localCandidates =
            {
                hinhAnh,
                Path.Combine(baseDir, hinhAnh),
                Path.Combine(baseDir, "Images", hinhAnh),
                Path.Combine(baseDir, "Images", "Menu", hinhAnh),
                Path.Combine(baseDir, "Assets", hinhAnh)
            };

            foreach (string path in localCandidates)
            {
                try
                {
                    if (File.Exists(path))
                        return await File.ReadAllBytesAsync(path);
                }
                catch { }
            }

            // 3. Thử tải từ static files của CafeServer (/images/menu/... hoặc /images/...)
            string serverBase = AppSession.ServerUrl.TrimEnd('/');
            string safeRel = hinhAnh.TrimStart('/').Replace('\\', '/');
            string[] serverUrls =
            {
                $"{serverBase}/images/menu/{safeRel}",
                $"{serverBase}/images/{safeRel}"
            };

            foreach (string url in serverUrls)
            {
                try
                {
                    using var resp = await _menuImgHttp.GetAsync(url);
                    if (resp.IsSuccessStatusCode)
                    {
                        string? contentType = resp.Content.Headers.ContentType?.MediaType;
                        if (contentType != null && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                            return await resp.Content.ReadAsByteArrayAsync();
                    }
                }
                catch { }
            }

            return null;
        }

        private sealed class MenuThumbnailBox : Control
        {
            private readonly string _category;
            private readonly string _itemName;
            private readonly int _topRadius;
            private Bitmap? _photo;

            public MenuThumbnailBox(string category, string itemName, int topRadius)
            {
                _category = category ?? string.Empty;
                _itemName = itemName ?? string.Empty;
                _topRadius = Math.Max(4, topRadius);
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            public void SetPhoto(Bitmap bmp)
            {
                _photo?.Dispose();
                _photo = bmp;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (Width <= 0 || Height <= 0) return;

                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                using var clipPath = CreateTopRoundedPath(new Rectangle(0, 0, Width, Height), _topRadius);
                var prevClip = g.Clip;
                g.SetClip(clipPath);

                if (_photo != null)
                {
                    // Center-crop cover fill
                    float scale = Math.Max((float)Width / _photo.Width, (float)Height / _photo.Height);
                    float drawW = _photo.Width * scale;
                    float drawH = _photo.Height * scale;
                    float dx = (Width - drawW) / 2f;
                    float dy = (Height - drawH) / 2f;
                    g.DrawImage(_photo, dx, dy, drawW, drawH);

                    using var topShade = new LinearGradientBrush(new Rectangle(0, 0, Width, 38),
                        Color.FromArgb(70, 20, 14, 10), Color.FromArgb(0, 20, 14, 10), LinearGradientMode.Vertical);
                    g.FillRectangle(topShade, 0, 0, Width, 38);
                }
                else
                {
                    var (c1, c2, accent) = ResolvePalette(_category);
                    using var bgGrad = new LinearGradientBrush(ClientRectangle, c1, c2, 135f);
                    g.FillRectangle(bgGrad, ClientRectangle);

                    // Vòng tròn trang trí mềm
                    using var circleBrush = new SolidBrush(Color.FromArgb(45, Color.White));
                    g.FillEllipse(circleBrush, Width - 74, -22, 92, 92);
                    g.FillEllipse(circleBrush, -24, Height - 44, 72, 72);

                    DrawCategoryIllustration(g, Width, Height, _category, accent);
                }

                g.Clip = prevClip;
            }

            private static (Color C1, Color C2, Color Accent) ResolvePalette(string cat)
            {
                if (cat.Contains("Cà phê", StringComparison.OrdinalIgnoreCase))
                    return (Color.FromArgb(244, 232, 220), Color.FromArgb(228, 204, 181), Color.FromArgb(111, 70, 44));
                if (cat.Contains("Trà sữa", StringComparison.OrdinalIgnoreCase))
                    return (Color.FromArgb(250, 238, 220), Color.FromArgb(238, 214, 180), Color.FromArgb(164, 104, 48));
                if (cat.Contains("Trà trái cây", StringComparison.OrdinalIgnoreCase))
                    return (Color.FromArgb(230, 246, 236), Color.FromArgb(202, 234, 214), Color.FromArgb(42, 132, 86));
                if (cat.Contains("Đá xay", StringComparison.OrdinalIgnoreCase))
                    return (Color.FromArgb(228, 240, 250), Color.FromArgb(198, 222, 244), Color.FromArgb(48, 106, 162));
                return (Color.FromArgb(252, 236, 228), Color.FromArgb(242, 212, 196), Color.FromArgb(174, 88, 52));
            }

            private static void DrawCategoryIllustration(Graphics g, int w, int h, string cat, Color accent)
            {
                float cx = w / 2f;
                float cy = h / 2f + 8f;
                using var fill = new SolidBrush(Color.FromArgb(220, accent));
                using var soft = new SolidBrush(Color.FromArgb(85, accent));
                using var pen = new Pen(accent, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

                if (cat.Contains("Bánh", StringComparison.OrdinalIgnoreCase))
                {
                    // Hình lát bánh tam giác + lớp kem
                    var pts = new[] { new PointF(cx - 24, cy + 16), new PointF(cx + 24, cy + 16), new PointF(cx + 16, cy - 14), new PointF(cx - 18, cy - 4) };
                    g.FillPolygon(soft, pts);
                    g.DrawPolygon(pen, pts);
                    g.DrawLine(pen, cx - 20, cy + 5, cx + 20, cy + 5);
                    g.FillEllipse(fill, cx - 4, cy - 20, 10, 10);
                }
                else if (cat.Contains("Trà sữa", StringComparison.OrdinalIgnoreCase))
                {
                    // Ly trà sữa + ống hút + trân châu
                    var cup = new[] { new PointF(cx - 16, cy - 14), new PointF(cx + 16, cy - 14), new PointF(cx + 12, cy + 18), new PointF(cx - 12, cy + 18) };
                    g.FillPolygon(soft, cup);
                    g.DrawPolygon(pen, cup);
                    g.DrawLine(pen, cx + 3, cy - 26, cx - 2, cy - 14);
                    g.FillEllipse(fill, cx - 8, cy + 8, 5, 5);
                    g.FillEllipse(fill, cx - 1, cy + 10, 5, 5);
                    g.FillEllipse(fill, cx + 5, cy + 7, 5, 5);
                }
                else if (cat.Contains("Đá xay", StringComparison.OrdinalIgnoreCase))
                {
                    // Ly đá xay có nắp vòm kem
                    g.FillPie(soft, cx - 16, cy - 24, 32, 24, 180, 180);
                    g.DrawArc(pen, cx - 16, cy - 24, 32, 24, 180, 180);
                    var cup = new[] { new PointF(cx - 16, cy - 12), new PointF(cx + 16, cy - 12), new PointF(cx + 11, cy + 18), new PointF(cx - 11, cy + 18) };
                    g.FillPolygon(soft, cup);
                    g.DrawPolygon(pen, cup);
                    g.DrawLine(pen, cx, cy - 30, cx, cy - 22);
                }
                else if (cat.Contains("Trà trái cây", StringComparison.OrdinalIgnoreCase))
                {
                    // Ly trà trái cây + lát cam + lá trà
                    var cup = new[] { new PointF(cx - 15, cy - 12), new PointF(cx + 15, cy - 12), new PointF(cx + 11, cy + 18), new PointF(cx - 11, cy + 18) };
                    g.FillPolygon(soft, cup);
                    g.DrawPolygon(pen, cup);
                    g.DrawArc(pen, cx + 6, cy - 22, 16, 16, 200, 220);
                    g.DrawLine(pen, cx - 6, cy - 24, cx - 2, cy - 12);
                }
                else
                {
                    // Tách cà phê nóng + làn khói
                    var cupRect = new RectangleF(cx - 18, cy - 8, 32, 24);
                    g.FillRectangle(soft, cupRect);
                    g.DrawRectangle(pen, cupRect.X, cupRect.Y, cupRect.Width, cupRect.Height);
                    g.DrawArc(pen, cx + 10, cy - 4, 12, 14, -90, 180);
                    g.DrawLine(pen, cx - 22, cy + 19, cx + 20, cy + 19);
                    g.DrawArc(pen, cx - 10, cy - 22, 8, 12, 90, 180);
                    g.DrawArc(pen, cx + 2, cy - 22, 8, 12, 90, 180);
                }
            }

            private static GraphicsPath CreateTopRoundedPath(Rectangle r, int radius)
            {
                int d = radius * 2;
                var path = new GraphicsPath();
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
                path.CloseFigure();
                return path;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _photo?.Dispose();
                    _photo = null;
                }
                base.Dispose(disposing);
            }
        }

        private void RenderCart()
        {
            int S(int px) => CafeTheme.Scale(this, px);

            flpCart.SuspendLayout();
            ClearControlsWithDispose(flpCart.Controls);

            int availW = Math.Max(S(260), flpCart.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(20));

            if (_cart.Count == 0)
            {
                flpCart.Controls.Add(new Label
                {
                    Text = "Chưa có món nào trong giỏ.\nHãy chọn đồ uống ở thực đơn bên trái!",
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    Size = new Size(availW, S(64)),
                    Padding = new Padding(S(8), S(18), S(8), S(8))
                });
            }
            else
            {
                var summaryFont = CafeTheme.FontSmall(8.4f);
                for (int i = 0; i < _cart.Count; i++)
                {
                    int idx = i;
                    var line = _cart[idx];

                    int pad = S(12);
                    int innerW = availW - pad * 2;
                    int priceW = S(112);
                    int nameW = Math.Max(S(120), innerW - priceW - S(6));

                    int summaryH = Math.Max(
                        S(22),
                        TextRenderer.MeasureText(line.SummaryText, summaryFont, new Size(innerW, 0), TextFormatFlags.WordBreak).Height + S(4));

                    int rowH = S(82) + summaryH;

                    var row = new RoundedPanel
                    {
                        Size = new Size(availW, rowH),
                        Margin = new Padding(0, 0, 0, S(10)),
                        BorderRadius = S(11),
                        FillColor = CafeTheme.SoftInputBg,
                        BorderColor = CafeTheme.BorderNormal
                    };

                    row.Controls.Add(new Label
                    {
                        Text = line.TenMon,
                        Font = CafeTheme.FontBodyBold(9.6f),
                        ForeColor = CafeTheme.TextPrimary,
                        Location = new Point(pad, S(10)),
                        Size = new Size(nameW, S(24)),
                        AutoEllipsis = true
                    });

                    row.Controls.Add(new Label
                    {
                        Text = $"{line.LineTotal:N0} đ",
                        Font = CafeTheme.FontBodyBold(9.6f),
                        ForeColor = CafeTheme.CoffeePrimary,
                        TextAlign = ContentAlignment.MiddleRight,
                        Location = new Point(availW - pad - priceW, S(10)),
                        Size = new Size(priceW, S(24))
                    });

                    row.Controls.Add(new Label
                    {
                        Text = line.SummaryText,
                        Font = summaryFont,
                        ForeColor = CafeTheme.TextSecondary,
                        Location = new Point(pad, S(36)),
                        Size = new Size(innerW, summaryH)
                    });

                    int ctrlY = rowH - S(40);
                    var btnDec = new RoundedButton
                    {
                        Text = "−",
                        Location = new Point(pad, ctrlY),
                        Size = new Size(S(32), S(30)),
                        BorderRadius = S(7),
                        NormalColor = Color.White,
                        HoverColor = CafeTheme.BorderNormal,
                        ForeColor = CafeTheme.EspressoDark,
                        BorderColor = CafeTheme.BorderNormal,
                        BorderThickness = 1f,
                        Font = StepQtyBtnFont
                    };

                    var lblQtyItem = new Label
                    {
                        Text = line.SoLuong.ToString(),
                        Font = CafeTheme.FontBodyBold(10f),
                        ForeColor = CafeTheme.EspressoDark,
                        TextAlign = ContentAlignment.MiddleCenter,
                        Location = new Point(pad + S(34), ctrlY),
                        Size = new Size(S(34), S(30))
                    };

                    var btnInc = new RoundedButton
                    {
                        Text = "+",
                        Location = new Point(pad + S(70), ctrlY),
                        Size = new Size(S(32), S(30)),
                        BorderRadius = S(7),
                        NormalColor = Color.White,
                        HoverColor = CafeTheme.BorderNormal,
                        ForeColor = CafeTheme.EspressoDark,
                        BorderColor = CafeTheme.BorderNormal,
                        BorderThickness = 1f,
                        Font = StepQtyBtnFont
                    };

                    var btnDel = new RoundedButton
                    {
                        Text = "Xóa",
                        Location = new Point(availW - pad - S(58), ctrlY),
                        Size = new Size(S(58), S(30)),
                        BorderRadius = S(7),
                        NormalColor = Color.FromArgb(254, 236, 236),
                        HoverColor = Color.FromArgb(252, 210, 210),
                        ForeColor = CafeTheme.DangerRed,
                        Font = CafeTheme.FontSmall(8.8f)
                    };

                    btnDec.Click += (s, e) => { if (line.SoLuong > 1) line.SoLuong--; else _cart.RemoveAt(idx); RenderCart(); };
                    btnInc.Click += (s, e) => { if (line.SoLuong < 50) line.SoLuong++; RenderCart(); };
                    btnDel.Click += (s, e) => { _cart.RemoveAt(idx); RenderCart(); };

                    row.Controls.AddRange(new Control[] { btnDec, lblQtyItem, btnInc, btnDel });
                    flpCart.Controls.Add(row);
                }
            }

            int totalQty = _cart.Sum(x => x.SoLuong);
            decimal totalMoney = _cart.Sum(x => x.LineTotal);
            lblCartCount.Text = $"{totalQty} ly/món";
            lblCartTotal.Text = $"Tổng cộng: {totalMoney:N0} đ";
            int estMins = EstimateCartMinutes();
            lblCartEta.Text = totalQty > 0
                ? $"Dự kiến pha chế: ~{estMins} phút"
                : "Thời gian dự kiến: —";
            btnPlaceOrder.Enabled = _cart.Count > 0;

            flpCart.ResumeLayout();
        }

        private int EstimateCartMinutes()
        {
            if (_cart.Count == 0) return 0;
            double mins = 2.0;
            foreach (var c in _cart)
            {
                double perItem = c.TenMon.Contains("Freeze", StringComparison.OrdinalIgnoreCase) || c.TenMon.Contains("Đá Xay", StringComparison.OrdinalIgnoreCase)
                    ? 3.0
                    : c.TenMon.Contains("Bánh", StringComparison.OrdinalIgnoreCase) ? 1.0 : 1.8;
                mins += perItem * c.SoLuong + (c.SelectedToppings.Count > 0 ? 0.5 * c.SoLuong : 0);
            }
            return Math.Clamp((int)Math.Ceiling(mins), 2, 45);
        }

        private async void BtnPlaceOrder_Click(object? sender, EventArgs e)
        {
            if (_isClosing || _cart.Count == 0 || (!_isTakeaway && !AppSession.CurrentTableId.HasValue) || AppSession.CurrentUser == null) return;

            btnPlaceOrder.Enabled = false;
            btnPlaceOrder.Text = "Đang gửi đơn...";
            try
            {
                var req = new PlaceOrderRequest
                {
                    MaBan = _isTakeaway ? null : AppSession.CurrentTableId,
                    LoaiDon = _isTakeaway ? OrderTypes.MangVe : OrderTypes.TaiQuan,
                    MaKH = AppSession.CurrentUser.UserId,
                    Items = _cart.Select(c => new CartItemRequest
                    {
                        MaMon = c.MaMon,
                        SoLuong = c.SoLuong,
                        Size = c.Size,
                        MucDa = c.MucDa,
                        MucDuong = c.MucDuong,
                        ToppingIds = c.SelectedToppings.Select(t => t.MaTopping).ToList(),
                        GhiChuThem = c.GhiChuThem
                    }).ToList()
                };

                var res = await ApiService.PostAsync<PlaceOrderRequest, OrderDto>("api/orders/place", req);
                if (_isClosing || IsDisposed || Disposing) return;

                if (!res.Success)
                {
                    ShowAlertBanner($"Không thể đặt món: {res.Message}", isUrgent: true);
                    NotificationService.Push("Không thể đặt món", res.Message, NotificationKind.Warning);
                    await InitializeDataAsync();
                    return;
                }

                _cart.Clear();
                RenderCart();
                NotificationService.Push("Đặt món thành công", res.Message, NotificationKind.Success, "track");

                if (_isClosing || IsDisposed || Disposing) return;

                // UC07: Tự động chuyển sang màn hình Theo dõi trạng thái đơn
                SwitchTab(false);
                await LoadMyOrdersAsync();
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                {
                    btnPlaceOrder.Text = "GỬI ĐƠN ĐẶT MÓN";
                    btnPlaceOrder.Enabled = !_isClosing && _cart.Count > 0;
                }
            }
        }

        private async Task LoadMyOrdersAsync()
        {
            string url = _isTakeaway
                ? "api/orders/my-takeaway"
                : $"api/orders/by-table/{AppSession.CurrentTableId}";
            var res = await ApiService.GetAsync<List<OrderDto>>(url);
            if (IsDisposed || !IsHandleCreated || _isClosing) return;
            if (!res.Success || res.Data == null) return;

            var orders = res.Data;
            int activeCount = orders.Count(o => o.TrangThaiDon != OrderStatus.DaHuy);
            btnTabTrack.Text = $"2. Theo dõi trạng thái đơn ({activeCount})";

            flpOrders.SuspendLayout();
            ClearControlsWithDispose(flpOrders.Controls);

            if (orders.Count == 0)
            {
                flpOrders.Controls.Add(new Label
                {
                    Text = _isTakeaway
                        ? "Bạn chưa có đơn Mang về nào hôm nay. Hãy chuyển sang tab Thực đơn để gọi món!"
                        : "Bàn hiện chưa gửi đơn đặt món nào. Hãy chuyển sang tab Thực đơn để gọi món!",
                    Font = CafeTheme.FontBody(10.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Padding = new Padding(8, 20, 8, 8)
                });
            }
            else
            {
                foreach (var order in orders)
                    flpOrders.Controls.Add(CreateOrderTrackCard(order));
            }

            flpOrders.ResumeLayout();
        }

        private Panel CreateOrderTrackCard(OrderDto order)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            var (statusLabel, badgeColor, statusTone, stepIndex) = order.TrangThaiDon switch
            {
                OrderStatus.ChoXacNhan => ("CHỜ QUẦY XÁC NHẬN", CafeTheme.WarningAmber, CafeTheme.SemanticTone.Warning, 1),
                OrderStatus.DangPhaChe => ("ĐANG PHA CHẾ", CafeTheme.InfoBlue, CafeTheme.SemanticTone.Info, 2),
                OrderStatus.DaHoanThanh => (_isTakeaway ? "ĐÃ XONG - MỜI NHẬN ĐỒ" : "ĐÃ HOÀN THÀNH - ĐANG MANG RA BÀN", CafeTheme.SuccessGreen, CafeTheme.SemanticTone.Success, 3),
                OrderStatus.DaThanhToan => (!order.DaPhaCheXong
                    ? ("ĐÃ THANH TOÁN - ĐANG PHA CHẾ", CafeTheme.InfoBlue, CafeTheme.SemanticTone.Info, 2)
                    : ("ĐÃ THANH TOÁN - HOÀN TẤT", CafeTheme.SuccessGreen, CafeTheme.SemanticTone.Success, 3)),
                OrderStatus.DaHuy => ("ĐÃ HỦY", CafeTheme.DangerRed, CafeTheme.SemanticTone.Danger, 0),
                _ => (order.TrangThaiDon, CafeTheme.TextSecondary, CafeTheme.SemanticTone.Neutral, 0)
            };

            int cardW = Math.Max(S(760), flpOrders.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(24));
            bool showEta = (order.TrangThaiDon == OrderStatus.ChoXacNhan || order.TrangThaiDon == OrderStatus.DangPhaChe)
                           && order.ThoiGianDuKienPhut > 0;
            int etaRowH = showEta ? S(30) : 0;
            int cardH = S(142) + etaRowH + order.Items.Count * S(38);
            var card = new RoundedPanel
            {
                Size = new Size(cardW, cardH),
                Margin = new Padding(0, 0, 0, S(14)),
                BorderRadius = S(14),
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                TopAccentColor = badgeColor,
                TopAccentHeight = S(6)
            };

            card.Controls.Add(new Label
            {
                Text = $"Đơn hàng #{order.MaHD}  •  Đặt lúc {order.NgayLap:HH:mm:ss dd/MM/yyyy}",
                Font = CafeTheme.FontHeading(11.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(S(20), S(18)),
                AutoSize = true
            });

            var badge = new PillBadge
            {
                Text = statusLabel,
                Font = OrderStatusFont,
                Location = new Point(cardW - S(320), S(15)),
                Size = new Size(S(300), S(30))
            };
            badge.ApplyTone(statusTone);
            card.Controls.Add(badge);

            // Thanh tiến độ 3 bước
            string[] steps = { "1. Chờ xác nhận", "2. Đang pha chế", "3. Đã hoàn thành" };
            for (int i = 0; i < 3; i++)
            {
                bool reached = stepIndex >= (i + 1);
                var lblStep = new PillBadge
                {
                    Text = steps[i],
                    Font = CafeTheme.FontBodyBold(8.8f),
                    Location = new Point(S(20) + i * S(215), S(54)),
                    Size = new Size(S(200), S(30))
                };
                lblStep.ApplyTone(reached ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Neutral);
                card.Controls.Add(lblStep);
            }

            int iy = S(96);
            if (showEta)
            {
                DateTime readyAt = order.ThoiGianDuKienXong ?? order.NgayLap.AddMinutes(order.ThoiGianDuKienPhut);
                int remainMin = Math.Max(0, (int)Math.Ceiling((readyAt - DateTime.Now).TotalMinutes));
                string etaText = remainMin > 0
                    ? $"Dự kiến làm món: ~{order.ThoiGianDuKienPhut} phút  •  Xong khoảng {readyAt:HH:mm} (còn ~{remainMin} phút)"
                    : $"Dự kiến làm món: ~{order.ThoiGianDuKienPhut} phút  •  Sắp hoàn tất (dự kiến {readyAt:HH:mm})";
                card.Controls.Add(new Label
                {
                    Text = etaText,
                    Font = CafeTheme.FontBodyBold(9.2f),
                    ForeColor = CafeTheme.InfoBlue,
                    Location = new Point(S(22), S(92)),
                    Size = new Size(cardW - S(44), S(24))
                });
                iy += etaRowH;
            }
            foreach (var item in order.Items)
            {
                string noteSuffix = string.IsNullOrWhiteSpace(item.GhiChu) ? string.Empty : $"   ({item.GhiChu})";
                card.Controls.Add(new Label
                {
                    Text = $"• {item.TenMon}  x{item.SoLuong}{noteSuffix}",
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(S(24), iy),
                    Size = new Size(cardW - S(230), S(28)),
                    AutoEllipsis = true
                });
                card.Controls.Add(new Label
                {
                    Text = $"{item.ThanhTien:N0} đ",
                    Font = CafeTheme.FontBodyBold(9.5f),
                    ForeColor = CafeTheme.CoffeePrimary,
                    TextAlign = ContentAlignment.MiddleRight,
                    Location = new Point(cardW - S(200), iy),
                    Size = new Size(S(180), S(28))
                });
                iy += S(36);
            }

            // Tổng tiền + Nút Yêu cầu hủy món (UC08)
            card.Controls.Add(new Label
            {
                Text = $"Tổng đơn: {order.TongTien:N0} đ",
                Font = CafeTheme.FontHeading(11.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(S(20), cardH - S(42)),
                AutoSize = true
            });

            if (order.TrangThaiDon == OrderStatus.ChoXacNhan)
            {
                var btnCancel = new RoundedButton
                {
                    Text = "Yêu cầu hủy đơn",
                    Location = new Point(cardW - S(186), cardH - S(46)),
                    Size = new Size(S(166), S(36)),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48),
                    Font = CafeTheme.FontBodyBold(9f)
                };
                btnCancel.Click += async (s, e) =>
                {
                    btnCancel.Enabled = false;
                    var res = await ApiService.PostAsync<object, string>($"api/orders/cancel-by-customer/{order.MaHD}", new { });
                    NotificationService.Push(
                        res.Success ? $"Đã hủy đơn #{order.MaHD}" : "Không thể hủy đơn",
                        res.Message,
                        res.Success ? NotificationKind.Info : NotificationKind.Warning,
                        "track");
                    await LoadMyOrdersAsync();
                };
                card.Controls.Add(btnCancel);
            }
            else if (_isTakeaway && (order.TrangThaiDon == OrderStatus.DangPhaChe || order.TrangThaiDon == OrderStatus.DaHoanThanh))
            {
                var btnPayOrder = new RoundedButton
                {
                    Text = "Thanh toán VietQR",
                    Location = new Point(cardW - S(186), cardH - S(46)),
                    Size = new Size(S(166), S(36)),
                    NormalColor = CafeTheme.InfoBlue,
                    HoverColor = Color.FromArgb(32, 86, 145),
                    Font = CafeTheme.FontBodyBold(9f)
                };
                btnPayOrder.Click += async (s, e) => await OpenTakeawayOrderPaymentAsync(order.MaHD);
                card.Controls.Add(btnPayOrder);
            }

            return card;
        }

        private void PositionNotifDrawer()
        {
            if (pnlNotifDrawer == null || IsDisposed) return;
            int w = Math.Min(420, Math.Max(320, ClientSize.Width - 40));
            int h = Math.Min(500, Math.Max(280, ClientSize.Height - 110));
            pnlNotifDrawer.Size = new Size(w, h);
            pnlNotifDrawer.Location = new Point(ClientSize.Width - w - 18, 78);
        }

        private void ToggleNotificationDrawer()
        {
            PositionNotifDrawer();
            pnlNotifDrawer.Toggle();
            btnNotif.UnreadCount = NotificationService.UnreadCount;
        }

        private void HandleNotificationsChanged()
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                btnNotif.UnreadCount = NotificationService.UnreadCount;
                if (pnlNotifDrawer.Visible)
                    pnlNotifDrawer.RenderItems();
            });
        }

        private void HandleSupportResolved(SupportResolvedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed || _isClosing || _isTakeaway) return;
            if (evt.MaBan != AppSession.CurrentTableId) return;

            BeginInvoke(() =>
            {
                if (IsDisposed || _isClosing) return;
                NotificationService.Push(
                    "Đã xử lý yêu cầu hỗ trợ",
                    $"Nhân viên đã tiếp nhận và hoàn tất yêu cầu hỗ trợ #{evt.MaYC} tại {evt.TenBan}.",
                    NotificationKind.Success);
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            bool match = _isTakeaway
                ? (evt.LoaiDon == OrderTypes.MangVe && evt.MaKH == AppSession.CurrentUser?.UserId)
                : (evt.MaBan == AppSession.CurrentTableId);
            if (!match) return;

            BeginInvoke(async () =>
            {
                if (!string.IsNullOrWhiteSpace(evt.Message) && evt.TrangThaiDon != OrderStatus.DaThanhToan)
                {
                    var kind = evt.TrangThaiDon switch
                    {
                        OrderStatus.DaHoanThanh => NotificationKind.Success,
                        OrderStatus.DaHuy => NotificationKind.Warning,
                        _ => NotificationKind.Info
                    };
                    string title = evt.TrangThaiDon switch
                    {
                        OrderStatus.DangPhaChe => $"Đơn #{evt.MaHD} đang pha chế",
                        OrderStatus.DaHoanThanh => $"Đơn #{evt.MaHD} đã pha xong",
                        OrderStatus.DaHuy => $"Đơn #{evt.MaHD} đã hủy",
                        _ => $"Cập nhật đơn #{evt.MaHD}"
                    };
                    NotificationService.Push(title, evt.Message, kind, "track");
                }
                await LoadMyOrdersAsync();
            });
        }

        private void HandleMenuRefreshed()
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () => await InitializeDataAsync());
        }

        private void HandleConnectionChanged(bool connected, string msg)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(() =>
            {
                badgeConn.Text = $"● {msg}";
                badgeConn.ApplyTone(connected ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Warning);
            });
        }

        private void HandleTableSessionEnded(TableSessionEndedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed || _isClosing || _isTakeaway) return;
            if (evt.MaBan != AppSession.CurrentTableId) return;

            BeginInvoke(() =>
            {
                if (_isClosing || IsDisposed) return;
                _isClosing = true;
                string reason = string.IsNullOrWhiteSpace(evt.Reason)
                    ? $"Quầy đã giải phóng {evt.TenBan}. Phiên đặt món đã kết thúc."
                    : evt.Reason;

                NotificationService.Push("Phiên bàn đã kết thúc", reason, NotificationKind.Info);
                MessageBox.Show(this, reason, "Phiên bàn đã kết thúc", MessageBoxButtons.OK, MessageBoxIcon.Information);

                if (!IsDisposed)
                {
                    ReturnToTableSelection = true;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            });
        }

        private void HandleTableTransferred(TableTransferredEvent evt)
        {
            if (!IsHandleCreated || IsDisposed || _isClosing || _isTakeaway) return;
            if (evt.FromMaBan != AppSession.CurrentTableId) return;

            BeginInvoke(async () =>
            {
                if (_isClosing || IsDisposed) return;

                await SignalRService.LeaveTableGroupAsync(evt.FromMaBan);
                AppSession.CurrentTableId = evt.ToMaBan;
                AppSession.CurrentTableName = evt.ToTenBan;
                await SignalRService.JoinTableGroupAsync(evt.ToMaBan);
                if (_isClosing || IsDisposed || !IsHandleCreated) return;

                var user = AppSession.CurrentUser;
                Text = $"Đặt món tại bàn — {evt.ToTenBan} | The UIT Coffee";
                lblCartTitle.Text = $"GIỎ HÀNG ({evt.ToTenBan})";
                if (user != null)
                    lblUserSub.Text = $"{evt.ToTenBan}  •  {user.FullName} ({user.DiemTichLuy} điểm • {user.HangThanhVien ?? "Thành viên"})";

                await LoadMyOrdersAsync();

                NotificationService.Push(
                    evt.IsMerge ? "Đã gộp bàn" : "Đã chuyển bàn",
                    evt.Message,
                    NotificationKind.Info,
                    "track");
            });
        }

        private void HandleItemOutOfStock(ItemOutOfStockEvent evt)
        {
            if (!IsHandleCreated || IsDisposed || _isClosing) return;
            bool match = _isTakeaway
                ? (!evt.MaBan.HasValue && (!evt.MaKH.HasValue || evt.MaKH == AppSession.CurrentUser?.UserId))
                : (!evt.MaBan.HasValue || evt.MaBan.Value == AppSession.CurrentTableId);
            if (!match) return;

            BeginInvoke(async () =>
            {
                if (_isClosing || IsDisposed) return;
                await InitializeDataAsync();
                if (_isClosing || IsDisposed || !IsHandleCreated) return;
                string msg = evt.Message + " Quý khách vui lòng chọn món khác trên thực đơn nhé!";
                ShowAlertBanner(msg, isUrgent: true);
                NotificationService.Push(
                    "Thông báo hết món",
                    msg,
                    NotificationKind.Warning,
                    "track");
            });
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            bool match = _isTakeaway
                ? (evt.LoaiDon == OrderTypes.MangVe && evt.MaKH == AppSession.CurrentUser?.UserId)
                : (evt.MaBan == AppSession.CurrentTableId);
            if (!match) return;

            BeginInvoke(async () =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (evt.Receipt != null && AppSession.CurrentUser != null)
                {
                    AppSession.CurrentUser.DiemTichLuy = evt.Receipt.TongDiemMoi;
                    AppSession.CurrentUser.HangThanhVien = evt.Receipt.HangThanhVienMoi ?? AppSession.CurrentUser.HangThanhVien;
                    lblUserSub.Text = _isTakeaway
                        ? $"MUA MANG VỀ  •  {AppSession.CurrentUser.FullName} ({AppSession.CurrentUser.DiemTichLuy} điểm • {AppSession.CurrentUser.HangThanhVien})"
                        : $"{AppSession.CurrentTableName}  •  {AppSession.CurrentUser.FullName} ({AppSession.CurrentUser.DiemTichLuy} điểm • {AppSession.CurrentUser.HangThanhVien})";
                }

                // Nếu hộp thoại thanh toán đang mở -> để hộp thoại tự hiển thị màn hình Thành công & ghi log
                if (_isInPaymentDialog) return;

                string pts = evt.Receipt != null && evt.Receipt.DiemCongThem > 0
                    ? $" (+{evt.Receipt.DiemCongThem} điểm • Tổng {evt.Receipt.TongDiemMoi} điểm • {evt.Receipt.HangThanhVienMoi})"
                    : "";

                NotificationService.Push(
                    "Thanh toán hoàn tất",
                    $"Cảm ơn Quý khách đã thanh toán {evt.TongThanhToan:N0} đ ({evt.PhuongThucTT})!{pts}",
                    NotificationKind.Success);

                if (_isTakeaway)
                {
                    await LoadMyOrdersAsync();
                    return;
                }

                if (evt.TableReleased)
                {
                    _isClosing = true;
                    ReturnToTableSelection = true;
                    DialogResult = DialogResult.OK;
                    Close();
                }
            });
        }

        private async Task OpenTakeawayOrderPaymentAsync(int maHD)
        {
            if (_isClosing) return;
            _isInPaymentDialog = true;
            try
            {
                using var dlg = new FrmCustomerPaymentDialog(null, $"Mang về #{maHD}", maHD);
                dlg.ShowDialog(this);
                if (!IsDisposed && IsHandleCreated && !_isClosing)
                    await LoadMyOrdersAsync();
            }
            finally
            {
                _isInPaymentDialog = false;
            }
        }

        private void BtnRequestPayment_Click(object? sender, EventArgs e)
        {
            if (_isClosing || !AppSession.CurrentTableId.HasValue) return;
            _isInPaymentDialog = true;
            try
            {
                using var dlg = new FrmCustomerPaymentDialog(AppSession.CurrentTableId.Value, AppSession.CurrentTableName ?? "Bàn");
                dlg.ShowDialog(this);
                if (dlg.PaidSuccessfully)
                {
                    _isClosing = true;
                    ReturnToTableSelection = true;
                    DialogResult = DialogResult.OK;
                    Close();
                }
            }
            finally
            {
                _isInPaymentDialog = false;
            }
        }

        private async void BtnLeaveTable_Click(object? sender, EventArgs e)
        {
            if (_isClosing) return;
            if (sender is Control ctrl) ctrl.Enabled = false;
            try
            {
                if (AppSession.CurrentTableId.HasValue)
                {
                    var res = await ApiService.PostAsync<object, string>($"api/tables/release/{AppSession.CurrentTableId.Value}", new { });
                    if (_isClosing || IsDisposed || Disposing) return;
                    if (!res.Success)
                    {
                        ShowAlertBanner($"Không thể rời bàn: {res.Message}");
                        NotificationService.Push("Không thể rời bàn", res.Message, NotificationKind.Warning);
                        return;
                    }
                }
                _isClosing = true;
                ReturnToTableSelection = true;
                DialogResult = DialogResult.Cancel;
                Close();
            }
            finally
            {
                if (!IsDisposed && !Disposing && !_isClosing && sender is Control c)
                    c.Enabled = true;
            }
        }

        private async void BtnLogout_Click(object? sender, EventArgs e)
        {
            if (_isClosing) return;
            _isClosing = true;
            if (sender is Control ctrl) ctrl.Enabled = false;
            btnPlaceOrder.Enabled = false;

            try
            {
                // Nếu chưa đặt món nào thì tự giải phóng bàn trước khi đăng xuất
                if (AppSession.CurrentTableId.HasValue)
                {
                    await ApiService.PostAsync<object, string>($"api/tables/release/{AppSession.CurrentTableId.Value}", new { });
                }
            }
            catch { }

            if (!IsDisposed && !Disposing)
            {
                DialogResult = DialogResult.Abort;
                Close();
            }
        }
    }
}