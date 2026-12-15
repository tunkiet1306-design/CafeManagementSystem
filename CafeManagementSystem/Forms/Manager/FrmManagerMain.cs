using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Forms.Kds;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;
using System.Media;

namespace CafeManagementSystem.Forms.Manager
{
    public class FrmManagerMain : Form
    {
        private Panel pnlSidebar = null!;
        private Panel pnlContentHost = null!;
        private Panel pnlToastBar = null!;
        private Label lblToastMessage = null!;
        private PillBadge badgeSignalR = null!;
        private Label lblClock = null!;

        private readonly Dictionary<string, NavButton> _navButtons = new();
        private readonly Dictionary<string, UserControl> _views = new();
        private string _activeKey = string.Empty;

        private UcManagerTables _ucTables = null!;
        private UcManagerOrders _ucOrders = null!;
        private UcManagerSupport _ucSupport = null!;

        private System.Windows.Forms.Timer _clockTimer = null!;
        private System.Windows.Forms.Timer _toastHideTimer = null!;
        private string? _toastTargetTab;

        public FrmManagerMain()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) =>
            {
                await RefreshBadgesAsync();
                SelectNav("tables");
            };

            SubscribeSignalR();
            FormClosed += (s, e) =>
            {
                UnsubscribeSignalR();
                _clockTimer?.Stop();
                _clockTimer?.Dispose();
                _toastHideTimer?.Stop();
                _toastHideTimer?.Dispose();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            bool isAdmin = user.RoleId == 1;

            Text = $"The UIT Coffee POS — {user.RoleName} ({user.FullName})";
            ClientSize = new Size(1380, 820);
            MinimumSize = new Size(1160, 700);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // ================= LEFT SIDEBAR =================
            pnlSidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 248,
                BackColor = CafeTheme.EspressoDark
            };
            pnlSidebar.Paint += PnlSidebar_Paint;

            // Brand top area
            var pnlBrand = new Panel
            {
                Dock = DockStyle.Top,
                Height = 148,
                BackColor = Color.Transparent
            };
            pnlBrand.Paint += (s, e) =>
            {
                CafeTheme.DrawCoffeeLogo(e.Graphics, 18, 16, 46);
                using var pen = new Pen(Color.FromArgb(65, 255, 255, 255), 1f);
                e.Graphics.DrawLine(pen, 18, pnlBrand.Height - 1, pnlBrand.Width - 18, pnlBrand.Height - 1);
            };

            pnlBrand.Controls.Add(new Label
            {
                Text = "THE UIT COFFEE",
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(72, 18),
                AutoSize = true
            });
            pnlBrand.Controls.Add(new Label
            {
                Text = "Quản lý quán cà phê",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(73, 42),
                AutoSize = true
            });

            // User profile mini-card
            var pnlUser = new RoundedPanel
            {
                Location = new Point(16, 76),
                Size = new Size(216, 56),
                BorderRadius = 10,
                FillColor = Color.FromArgb(58, 39, 30),
                BorderColor = Color.FromArgb(95, 68, 55)
            };
            pnlUser.Controls.Add(new Label
            {
                Text = user.FullName,
                UseMnemonic = false,
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(12, 8),
                Size = new Size(192, 20)
            });
            pnlUser.Controls.Add(new Label
            {
                Text = isAdmin ? "Quản lý cửa hàng" : "Thu ngân ca trực",
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(12, 29),
                Size = new Size(192, 18)
            });
            pnlBrand.Controls.Add(pnlUser);

            // Sidebar bottom: Trạng thái kết nối + Đồng hồ + Đăng xuất
            var pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 122,
                BackColor = Color.Transparent,
                Padding = new Padding(16, 8, 16, 14)
            };
            pnlBottom.Paint += (s, e) =>
            {
                using var pen = new Pen(Color.FromArgb(55, 255, 255, 255), 1f);
                e.Graphics.DrawLine(pen, 18, 1, pnlBottom.Width - 18, 1);
            };

            badgeSignalR = new PillBadge
            {
                Text = SignalRService.IsConnected ? "● Đang trực tuyến" : "● Mất kết nối",
                FillColor = SignalRService.IsConnected ? CafeTheme.SuccessGreen : CafeTheme.DangerRed,
                Location = new Point(16, 12),
                Size = new Size(216, 26),
                Font = CafeTheme.FontSmall(8.4f)
            };

            lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy"),
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = Color.FromArgb(205, 190, 178),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(16, 44),
                Size = new Size(216, 20)
            };

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất ca làm",
                Location = new Point(16, 70),
                Size = new Size(216, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Font = CafeTheme.FontBodyBold(9.3f)
            };
            btnLogout.Click += (s, e) => Close();

            pnlBottom.Controls.AddRange(new Control[] { badgeSignalR, lblClock, btnLogout });

            // Sidebar Navigation List
            var flpNav = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(14, 12, 14, 10),
                BackColor = Color.Transparent
            };

            flpNav.Controls.Add(CreateNavSectionLabel("VẬN HÀNH QUẦY"));
            flpNav.Controls.Add(CreateNavItem("tables", "Sơ đồ bàn & Điều phối"));
            flpNav.Controls.Add(CreateNavItem("orders", "Duyệt đơn hàng"));
            flpNav.Controls.Add(CreateNavItem("support", "Yêu cầu hỗ trợ"));

            if (isAdmin)
            {
                flpNav.Controls.Add(CreateNavSectionLabel("QUẢN TRỊ CỬA HÀNG"));
                flpNav.Controls.Add(CreateNavItem("menu", "Thực đơn & Công thức"));
                flpNav.Controls.Add(CreateNavItem("inventory", "Kho nguyên liệu"));
                flpNav.Controls.Add(CreateNavItem("promo", "Khuyến mãi & Voucher"));
                flpNav.Controls.Add(CreateNavItem("staff", "Nhân sự & Phân quyền"));
                flpNav.Controls.Add(CreateNavItem("reports", "Doanh thu & Báo cáo"));

                flpNav.Controls.Add(CreateNavSectionLabel("KHU VỰC BAR"));
                var btnOpenKds = new RoundedButton
                {
                    Text = "Mở màn hình Quầy pha chế",
                    Size = new Size(220, 38),
                    Margin = new Padding(0, 4, 0, 4),
                    BorderRadius = 9,
                    NormalColor = Color.FromArgb(74, 49, 36),
                    HoverColor = CafeTheme.CoffeePrimary,
                    BorderColor = CafeTheme.CaramelAccent,
                    BorderThickness = 1f,
                    Font = CafeTheme.FontBodyBold(9f)
                };
                btnOpenKds.Click += async (s, e) =>
                {
                    await SignalRService.JoinAdditionalGroupAsync(SignalREvents.GroupKDS);
                    try
                    {
                        using var kds = new FrmKdsMain();
                        kds.ShowDialog(this);
                    }
                    finally
                    {
                        await SignalRService.LeaveAdditionalGroupAsync(SignalREvents.GroupKDS);
                    }
                    await RefreshBadgesAsync();
                };
                flpNav.Controls.Add(btnOpenKds);
            }
            else
            {
                flpNav.Controls.Add(CreateNavSectionLabel("CA LÀM VIỆC THU NGÂN"));
                flpNav.Controls.Add(new Label
                {
                    Text = "Bạn đang đăng nhập với quyền Thu ngân (Sơ đồ bàn, duyệt đơn, hỗ trợ khách và thanh toán).",
                    UseMnemonic = false,
                    Font = CafeTheme.FontSmall(8.2f),
                    ForeColor = Color.FromArgb(175, 160, 150),
                    BackColor = Color.Transparent,
                    Size = new Size(212, 54),
                    Margin = new Padding(4, 4, 4, 4)
                });
            }

            pnlSidebar.Controls.Add(flpNav);
            pnlSidebar.Controls.Add(pnlBottom);
            pnlSidebar.Controls.Add(pnlBrand);

            // ================= RIGHT MAIN AREA =================
            var pnlRightRoot = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

            // Toast notification bar (ẩn khi không có thông báo)
            pnlToastBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = CafeTheme.InfoBlue,
                Visible = false,
                Cursor = Cursors.Hand
            };
            lblToastMessage = new Label
            {
                Dock = DockStyle.Fill,
                Font = CafeTheme.FontBodyBold(9.8f),
                ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(20, 0, 120, 0),
                Cursor = Cursors.Hand
            };
            lblToastMessage.Click += (s, e) =>
            {
                pnlToastBar.Visible = false;
                if (!string.IsNullOrEmpty(_toastTargetTab) && _navButtons.ContainsKey(_toastTargetTab))
                    SelectNav(_toastTargetTab);
            };
            var btnCloseToast = new Label
            {
                Text = "✕ Đóng",
                Dock = DockStyle.Right,
                Width = 84,
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnCloseToast.Click += (s, e) => pnlToastBar.Visible = false;
            pnlToastBar.Controls.Add(lblToastMessage);
            pnlToastBar.Controls.Add(btnCloseToast);

            pnlContentHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = CafeTheme.CreamBg
            };

            // Khởi tạo sẵn 3 view vận hành cốt lõi
            _ucTables = new UcManagerTables();
            _ucOrders = new UcManagerOrders();
            _ucSupport = new UcManagerSupport();

            _ucTables.DataMutated += async () => await RefreshOperationalViewsAsync();
            _ucOrders.DataMutated += async () => await RefreshOperationalViewsAsync();
            _ucSupport.DataMutated += async () => await RefreshOperationalViewsAsync();

            _views["tables"] = _ucTables;
            _views["orders"] = _ucOrders;
            _views["support"] = _ucSupport;

            pnlRightRoot.Controls.Add(pnlContentHost);
            pnlRightRoot.Controls.Add(pnlToastBar);

            Controls.Add(pnlRightRoot);
            Controls.Add(pnlSidebar);

            _clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _clockTimer.Tick += (s, e) => lblClock.Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy");
            _clockTimer.Start();

            _toastHideTimer = new System.Windows.Forms.Timer { Interval = 9000 };
            _toastHideTimer.Tick += (s, e) =>
            {
                _toastHideTimer.Stop();
                pnlToastBar.Visible = false;
            };

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void PnlSidebar_Paint(object? sender, PaintEventArgs e)
        {
            using var grad = new LinearGradientBrush(
                pnlSidebar.ClientRectangle,
                CafeTheme.EspressoDark,
                Color.FromArgb(52, 34, 26),
                LinearGradientMode.Vertical);
            e.Graphics.FillRectangle(grad, pnlSidebar.ClientRectangle);
        }

        private static Label CreateNavSectionLabel(string text) => new()
        {
            Text = text,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            ForeColor = CafeTheme.CaramelAccent,
            BackColor = Color.Transparent,
            Size = new Size(216, 22),
            Margin = new Padding(4, 12, 0, 4)
        };

        private NavButton CreateNavItem(string key, string label)
        {
            var btn = new NavButton(label)
            {
                Size = new Size(216, 42),
                Margin = new Padding(0, 0, 0, 6)
            };
            btn.Click += (s, e) => SelectNav(key);
            _navButtons[key] = btn;
            return btn;
        }

        private void SelectNav(string key)
        {
            if (!_navButtons.ContainsKey(key)) return;
            _activeKey = key;

            foreach (var kv in _navButtons)
                kv.Value.IsActive = kv.Key == key;

            if (!_views.TryGetValue(key, out var view))
            {
                view = key switch
                {
                    "menu" => new UcAdminMenu(),
                    "inventory" => new UcAdminInventory(),
                    "promo" => new UcAdminPromo(),
                    "staff" => new UcAdminStaff(),
                    "reports" => new UcAdminReports(),
                    _ => _ucTables
                };
                _views[key] = view;
            }

            pnlContentHost.SuspendLayout();
            pnlContentHost.Controls.Clear();
            view.Dock = DockStyle.Fill;
            pnlContentHost.Controls.Add(view);
            pnlContentHost.ResumeLayout();

            // Tự động làm mới dữ liệu khi chuyển tab vận hành
            _ = key switch
            {
                "tables" => _ucTables.RefreshAsync(),
                "orders" => _ucOrders.RefreshAsync(),
                "support" => _ucSupport.RefreshAsync(),
                _ => Task.CompletedTask
            };
        }

        private void ShowToast(string message, Color bgColor, string? targetTab = null, bool playSound = true)
        {
            if (IsDisposed || !IsHandleCreated) return;
            lblToastMessage.Text = message + (targetTab != null ? "   (Nhấn để xem ngay →)" : "");
            pnlToastBar.BackColor = bgColor;
            _toastTargetTab = targetTab;
            pnlToastBar.Visible = true;
            _toastHideTimer.Stop();
            _toastHideTimer.Start();
            if (playSound) SystemSounds.Asterisk.Play();
        }

        private async Task RefreshOperationalViewsAsync()
        {
            await RefreshBadgesAsync();
            if (_activeKey == "tables") await _ucTables.RefreshAsync();
            else if (_activeKey == "orders") await _ucOrders.RefreshAsync();
            else if (_activeKey == "support") await _ucSupport.RefreshAsync();
        }

        private async Task RefreshBadgesAsync()
        {
            try
            {
                var ordersTask = ApiService.GetAsync<List<OrderDto>>("api/orders/active?status=ChoXacNhan");
                var supportTask = ApiService.GetAsync<List<SupportRequestDto>>("api/support/list?onlyPending=true");
                var invTask = _navButtons.ContainsKey("inventory")
                    ? ApiService.GetAsync<List<IngredientDto>>("api/admin/inventory/ingredients?onlyLowStock=true")
                    : Task.FromResult(ApiResponse<List<IngredientDto>>.Ok(new List<IngredientDto>()));

                await Task.WhenAll(ordersTask, supportTask, invTask);
                if (IsDisposed || !IsHandleCreated) return;

                if (ordersTask.Result.Success && ordersTask.Result.Data != null && _navButtons.TryGetValue("orders", out var btnOrd))
                    btnOrd.BadgeCount = ordersTask.Result.Data.Count;

                if (supportTask.Result.Success && supportTask.Result.Data != null && _navButtons.TryGetValue("support", out var btnSup))
                    btnSup.BadgeCount = supportTask.Result.Data.Count;

                if (invTask.Result.Success && invTask.Result.Data != null && _navButtons.TryGetValue("inventory", out var btnInv))
                    btnInv.BadgeCount = invTask.Result.Data.Count;
            }
            catch { }
        }

        private void SubscribeSignalR()
        {
            SignalRService.OnConnectionStateChanged += HandleConnectionState;
            SignalRService.OnTableStatusChanged += HandleTableChanged;
            SignalRService.OnNewOrderReceived += HandleNewOrder;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnSupportRequestReceived += HandleSupportReceived;
            SignalRService.OnSupportRequestResolved += HandleSupportResolved;
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
            SignalRService.OnItemOutOfStock += HandleItemOutOfStock;
            SignalRService.OnLowStockWarning += HandleLowStock;
        }

        private void UnsubscribeSignalR()
        {
            SignalRService.OnConnectionStateChanged -= HandleConnectionState;
            SignalRService.OnTableStatusChanged -= HandleTableChanged;
            SignalRService.OnNewOrderReceived -= HandleNewOrder;
            SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
            SignalRService.OnSupportRequestReceived -= HandleSupportReceived;
            SignalRService.OnSupportRequestResolved -= HandleSupportResolved;
            SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
            SignalRService.OnItemOutOfStock -= HandleItemOutOfStock;
            SignalRService.OnLowStockWarning -= HandleLowStock;
        }

        private void HandleConnectionState(bool connected, string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                badgeSignalR.Text = $"● {text}";
                badgeSignalR.FillColor = connected ? CafeTheme.SuccessGreen : CafeTheme.WarningAmber;
                badgeSignalR.Invalidate();
            });
        }

        private void HandleTableChanged(TableStatusChangedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () => await _ucTables.RefreshAsync());
        }

        private void HandleNewOrder(OrderDto order)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () =>
            {
                ShowToast($"🛎️ ĐƠN MỚI #{order.MaHD} từ {order.TenBan} ({order.Items.Sum(i => i.SoLuong)} món • {order.TongTien:N0} đ)!",
                    CafeTheme.WarningAmber, "orders");
                await RefreshOperationalViewsAsync();
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () =>
            {
                if (evt.TrangThaiDon == OrderStatus.DaHoanThanh)
                {
                    ShowToast($"☕ PHA CHẾ XONG: {evt.Message}", CafeTheme.SuccessGreen, "tables");
                }
                else if (evt.TrangThaiDon == OrderStatus.DaHuy)
                {
                    ShowToast($"⚠️ {evt.Message}", CafeTheme.EspressoMid, "orders", playSound: false);
                }
                await RefreshOperationalViewsAsync();
            });
        }

        private void HandleSupportReceived(SupportRequestDto req)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () =>
            {
                ShowToast($"🔔 GỌI HỖ TRỢ từ {req.TenBan}: {req.NoiDungYeuCau}", CafeTheme.DangerRed, "support");
                await RefreshOperationalViewsAsync();
            });
        }

        private void HandleSupportResolved(SupportResolvedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () => await RefreshOperationalViewsAsync());
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () =>
            {
                ShowToast($"✅ THANH TOÁN: {evt.Message}", CafeTheme.SuccessGreen, "tables");
                await RefreshOperationalViewsAsync();
            });
        }

        private void HandleItemOutOfStock(ItemOutOfStockEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                ShowToast($"🚨 KDS BÁO HẾT MÓN: {evt.Message}", CafeTheme.DangerRed, "orders");
            });
        }

        private void HandleLowStock(LowStockAlertDto evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () =>
            {
                ShowToast($"📦 {evt.Message}", CafeTheme.DangerRed, _navButtons.ContainsKey("inventory") ? "inventory" : null);
                await RefreshBadgesAsync();
            });
        }

        // Sidebar navigation item with crisp active pill, left caramel accent bar, and red badge counter
        private sealed class NavButton : Control
        {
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
                set { _badgeCount = value; Invalidate(); }
            }

            public NavButton(string text)
            {
                SetStyle(
                    ControlStyles.SupportsTransparentBackColor |
                    ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.UserPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.ResizeRedraw, true);
                Text = text;
                Cursor = Cursors.Hand;
                BackColor = Color.Transparent;
                Font = CafeTheme.FontBodyBold(9.5f);
            }

            protected override void OnMouseEnter(EventArgs e) { _isHovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _isHovered = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                var rect = new Rectangle(0, 0, Width - 1, Height - 1);
                if (_isActive || _isHovered)
                {
                    using var path = CafeTheme.CreateRoundedPath(rect, 10);
                    using var fill = new SolidBrush(_isActive ? Color.FromArgb(95, 62, 46) : Color.FromArgb(62, 42, 33));
                    g.FillPath(fill, path);

                    if (_isActive)
                    {
                        using var accent = new SolidBrush(CafeTheme.CaramelAccent);
                        g.FillRectangle(accent, 4, 10, 4, Height - 20);
                    }
                }

                int textRightPad = _badgeCount > 0 ? 44 : 12;
                var textRect = new Rectangle(16, 0, Width - 16 - textRightPad, Height);
                TextRenderer.DrawText(
                    g,
                    Text,
                    Font,
                    textRect,
                    _isActive ? Color.White : Color.FromArgb(228, 216, 206),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                if (_badgeCount > 0)
                {
                    string badgeText = _badgeCount > 99 ? "99+" : _badgeCount.ToString();
                    var badgeRect = new Rectangle(Width - 36, (Height - 22) / 2, 28, 22);
                    using var bPath = CafeTheme.CreateRoundedPath(badgeRect, 11);
                    using var bBrush = new SolidBrush(CafeTheme.DangerRed);
                    g.FillPath(bBrush, bPath);

                    TextRenderer.DrawText(
                        g,
                        badgeText,
                        new Font("Segoe UI", 8f, FontStyle.Bold),
                        badgeRect,
                        Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }
    }
}
