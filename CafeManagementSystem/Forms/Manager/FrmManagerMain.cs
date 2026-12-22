using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Forms.Kds;
using CafeManagementSystem.Forms.Staff;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.Forms.Manager
{
    public class FrmManagerMain : Form
    {
        private Panel pnlSidebar = null!;
        private Panel pnlContentHost = null!;
        private Panel pnlRightRoot = null!;
        private PillBadge badgeSignalR = null!;
        private Label lblClock = null!;
        private RoundedButton btnShiftAction = null!;
        private NotificationBellButton btnNotif = null!;
        private NotificationListDrawer pnlNotifDrawer = null!;

        private readonly Dictionary<string, NavButton> _navButtons = new();
        private readonly Dictionary<string, UserControl> _views = new();
        private string _activeKey = string.Empty;

        private UcManagerTables _ucTables = null!;
        private UcManagerOrders _ucOrders = null!;
        private UcManagerSupport _ucSupport = null!;

        private System.Windows.Forms.Timer _clockTimer = null!;
        private StaffCurrentShiftDto? _shiftState;

        public FrmManagerMain()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) =>
            {
                SelectNav("tables");
                await Task.WhenAll(RefreshBadgesAsync(), RefreshShiftStateAsync(), NotificationService.LoadHistoryAsync());
            };
            Shown += (s, e) =>
            {
                if (!IsDisposed)
                {
                    Activate();
                    BringToFront();
                }
            };

            SubscribeSignalR();
            NotificationService.OnNotificationsChanged += HandleNotificationsChanged;
            FormClosed += (s, e) =>
            {
                UnsubscribeSignalR();
                NotificationService.OnNotificationsChanged -= HandleNotificationsChanged;
                _clockTimer?.Stop();
                _clockTimer?.Dispose();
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

            // Brand top area + Shift Check-In button + Notification Bell button
            var pnlBrand = new Panel
            {
                Dock = DockStyle.Top,
                Height = 196,
                BackColor = Color.Transparent
            };
            pnlBrand.Paint += (s, e) =>
            {
                if (pnlBrand.ClientRectangle.Width <= 36 || pnlBrand.ClientRectangle.Height <= 2) return;
                CafeTheme.DrawCoffeeLogo(e.Graphics, 18, 12, 44);
                using var pen = new Pen(Color.FromArgb(65, 255, 255, 255), 1f);
                e.Graphics.DrawLine(pen, 18, pnlBrand.Height - 1, pnlBrand.Width - 18, pnlBrand.Height - 1);
            };

            pnlBrand.Controls.Add(new Label
            {
                Text = "THE UIT COFFEE",
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(70, 13),
                AutoSize = true
            });
            pnlBrand.Controls.Add(new Label
            {
                Text = "Quản lý quán cà phê",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(71, 36),
                AutoSize = true
            });

            // User profile mini-card
            var pnlUser = new RoundedPanel
            {
                Location = new Point(16, 64),
                Size = new Size(216, 48),
                BorderRadius = 10,
                FillColor = Color.FromArgb(58, 39, 30),
                BorderColor = Color.FromArgb(95, 68, 55)
            };
            pnlUser.Controls.Add(new Label
            {
                Text = user.FullName,
                UseMnemonic = false,
                Font = CafeTheme.FontBodyBold(9.3f),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(12, 5),
                Size = new Size(192, 19),
                AutoEllipsis = true
            });
            pnlUser.Controls.Add(new Label
            {
                Text = isAdmin ? "Quản lý cửa hàng" : "Thu ngân ca trực",
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.1f),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(12, 24),
                Size = new Size(192, 17),
                AutoEllipsis = true
            });
            pnlBrand.Controls.Add(pnlUser);

            // Nút Xác nhận vô ca / Tan ca (Check-in / Check-out nhận diện khuôn mặt)
            btnShiftAction = new RoundedButton
            {
                Text = "✓ Xác nhận vô ca",
                Location = new Point(16, 116),
                Size = new Size(216, 33),
                BorderRadius = 9,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnShiftAction.Click += async (s, e) => await OpenShiftDialogAsync();
            pnlBrand.Controls.Add(btnShiftAction);

            // Nút mở Danh sách thông báo (thay cho popup/toast)
            btnNotif = new NotificationBellButton("Danh sách thông báo")
            {
                Location = new Point(16, 154),
                Size = new Size(216, 33),
                UnreadCount = NotificationService.UnreadCount
            };
            btnNotif.Click += (s, e) => ToggleNotificationDrawer();
            pnlBrand.Controls.Add(btnNotif);

            // Sidebar bottom: Trạng thái kết nối + Đồng hồ + Đăng xuất
            var pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 104,
                BackColor = Color.Transparent,
                Padding = new Padding(16, 6, 16, 10)
            };
            pnlBottom.Paint += (s, e) =>
            {
                if (pnlBottom.Width <= 36 || pnlBottom.Height <= 2) return;
                using var pen = new Pen(Color.FromArgb(55, 255, 255, 255), 1f);
                e.Graphics.DrawLine(pen, 18, 1, pnlBottom.Width - 18, 1);
            };

            badgeSignalR = new PillBadge
            {
                Text = SignalRService.IsConnected ? "● Đang trực tuyến" : "● Mất kết nối",
                Location = new Point(16, 10),
                Size = new Size(216, 24),
                Font = CafeTheme.FontSmall(8.4f)
            };
            badgeSignalR.ApplyTone(SignalRService.IsConnected ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Danger);

            lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy"),
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = Color.FromArgb(215, 200, 188),
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(16, 38),
                Size = new Size(216, 18)
            };

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất ca làm",
                Location = new Point(16, 60),
                Size = new Size(216, 35),
                BorderRadius = 9,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnLogout.ApplyHeaderGhostStyle(isDanger: true);
            btnLogout.Click += (s, e) => Close();

            pnlBottom.Controls.AddRange(new Control[] { badgeSignalR, lblClock, btnLogout });

            // Sidebar Navigation List
            var flpNav = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(14, 8, 14, 6),
                BackColor = Color.Transparent
            };

            flpNav.Controls.Add(CreateNavSectionLabel("VẬN HÀNH QUẦY"));
            flpNav.Controls.Add(CreateNavItem("tables", "Sơ đồ bàn & Điều phối", CafeTheme.CafeIconKind.Table));
            flpNav.Controls.Add(CreateNavItem("orders", "Duyệt đơn hàng", CafeTheme.CafeIconKind.Receipt));
            flpNav.Controls.Add(CreateNavItem("support", "Yêu cầu hỗ trợ", CafeTheme.CafeIconKind.Support));
            flpNav.Controls.Add(CreateNavItem("reconciliation", "Đối soát & Giao ca", CafeTheme.CafeIconKind.Wallet));

            if (isAdmin)
            {
                flpNav.Controls.Add(CreateNavSectionLabel("QUẢN TRỊ CỬA HÀNG"));
                flpNav.Controls.Add(CreateNavItem("menu", "Thực đơn & Công thức", CafeTheme.CafeIconKind.Menu));
                flpNav.Controls.Add(CreateNavItem("inventory", "Kho nguyên liệu", CafeTheme.CafeIconKind.Box));
                flpNav.Controls.Add(CreateNavItem("promo", "Khuyến mãi & Voucher", CafeTheme.CafeIconKind.Tag));
                flpNav.Controls.Add(CreateNavItem("staff", "Nhân sự & Phân quyền", CafeTheme.CafeIconKind.Users));
                flpNav.Controls.Add(CreateNavItem("reports", "Doanh thu & Báo cáo", CafeTheme.CafeIconKind.Chart));

                flpNav.Controls.Add(CreateNavSectionLabel("KHU VỰC BAR"));
                var btnOpenKds = new RoundedButton
                {
                    Text = "Mở màn hình Quầy pha chế",
                    Size = new Size(216, 34),
                    Margin = new Padding(0, 3, 0, 4),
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
                        using var kds = new FrmKdsMain(openedFromManager: true);
                        kds.ShowDialog(this);
                    }
                    finally
                    {
                        await SignalRService.LeaveAdditionalGroupAsync(SignalREvents.GroupKDS);
                    }
                    await Task.WhenAll(RefreshBadgesAsync(), RefreshShiftStateAsync());
                    if (_views.TryGetValue("staff", out var staffView) && staffView is UcAdminStaff ucStaff)
                        await ucStaff.RefreshAllAsync();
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
            pnlRightRoot = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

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

            pnlNotifDrawer = new NotificationListDrawer(targetTab =>
            {
                if (!string.IsNullOrEmpty(targetTab) && _navButtons.ContainsKey(targetTab))
                    SelectNav(targetTab);
            }, anchorToggle: btnNotif);
            pnlNotifDrawer.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;

            pnlRightRoot.Controls.Add(pnlContentHost);
            pnlRightRoot.Controls.Add(pnlNotifDrawer);
            pnlNotifDrawer.BringToFront();
            pnlRightRoot.Resize += (s, e) => PositionNotifDrawer();

            Controls.Add(pnlRightRoot);
            Controls.Add(pnlSidebar);

            _clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _clockTimer.Tick += (s, e) => lblClock.Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy");
            _clockTimer.Start();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
            PositionNotifDrawer();
        }

        private void PnlSidebar_Paint(object? sender, PaintEventArgs e)
        {
            if (pnlSidebar.ClientRectangle.Width <= 0 || pnlSidebar.ClientRectangle.Height <= 0)
                return;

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
            Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
            ForeColor = CafeTheme.CaramelAccent,
            BackColor = Color.Transparent,
            Size = new Size(216, 18),
            Margin = new Padding(4, 5, 0, 1)
        };

        private NavButton CreateNavItem(string key, string label, CafeTheme.CafeIconKind iconKind)
        {
            var btn = new NavButton(label, iconKind)
            {
                Size = new Size(216, 33),
                Margin = new Padding(0, 0, 0, 2)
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
                    "reconciliation" => new UcShiftReconciliation(),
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
                "reconciliation" when view is UcShiftReconciliation ucRec => ucRec.RefreshAsync(),
                _ => Task.CompletedTask
            };
        }

        private void PositionNotifDrawer()
        {
            if (pnlNotifDrawer == null || pnlRightRoot == null || IsDisposed) return;
            int w = Math.Min(420, Math.Max(320, pnlRightRoot.ClientSize.Width - 28));
            int h = Math.Max(280, pnlRightRoot.ClientSize.Height - 24);
            pnlNotifDrawer.Location = new Point(12, 12);
            pnlNotifDrawer.Size = new Size(w, h);
        }

        private void ToggleNotificationDrawer()
        {
            PositionNotifDrawer();
            pnlNotifDrawer.Toggle();
            btnNotif.UnreadCount = NotificationService.UnreadCount;
        }

        private void HandleNotificationsChanged()
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                btnNotif.UnreadCount = NotificationService.UnreadCount;
                if (pnlNotifDrawer.Visible)
                    pnlNotifDrawer.RenderItems();
            });
        }

        private async Task RefreshShiftStateAsync()
        {
            var res = await ApiService.GetAsync<StaffCurrentShiftDto>("api/shifts/current");
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success || res.Data == null) return;

            _shiftState = res.Data;
            if (_shiftState.IsInShift && _shiftState.ActiveShift != null)
            {
                btnShiftAction.Text = $"● Tan ca ({_shiftState.ActiveShift.ThoiGianCheckIn:HH:mm})";
                btnShiftAction.NormalColor = CafeTheme.WarningAmber;
                btnShiftAction.HoverColor = Color.FromArgb(185, 108, 32);
            }
            else
            {
                btnShiftAction.Text = "✓ Xác nhận vô ca";
                btnShiftAction.NormalColor = CafeTheme.SuccessGreen;
                btnShiftAction.HoverColor = CafeTheme.SuccessHover;
            }
            btnShiftAction.Invalidate();
        }

        private async Task OpenShiftDialogAsync()
        {
            await RefreshShiftStateAsync();
            if (_shiftState == null || IsDisposed) return;

            using var dlg = new FrmShiftCheckInDialog(_shiftState, isCheckOut: _shiftState.IsInShift);
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                await RefreshShiftStateAsync();
                if (_views.TryGetValue("staff", out var staffView) && staffView is UcAdminStaff ucStaff)
                    await ucStaff.RefreshAllAsync();
            }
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
            SignalRService.OnStaffStatusChanged += HandleStaffStatusChanged;
            SignalRService.OnSessionRevoked += HandleSessionRevoked;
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
            SignalRService.OnStaffStatusChanged -= HandleStaffStatusChanged;
            SignalRService.OnSessionRevoked -= HandleSessionRevoked;
        }

        private void HandleConnectionState(bool connected, string text)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                badgeSignalR.Text = $"● {text}";
                badgeSignalR.ApplyTone(connected ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Warning);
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
                NotificationService.Push(
                    $"Đơn mới #{order.MaHD} ({order.TenBan})",
                    $"{order.Items.Sum(i => i.SoLuong)} món • {order.TongTien:N0} đ — Chờ xác nhận.",
                    NotificationKind.Warning,
                    "orders",
                    playSound: true);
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
                    NotificationService.Push("Pha chế hoàn tất", evt.Message, NotificationKind.Success, "tables");
                }
                else if (evt.TrangThaiDon == OrderStatus.DaHuy)
                {
                    NotificationService.Push("Đơn hàng đã hủy", evt.Message, NotificationKind.Warning, "orders");
                }
                await RefreshOperationalViewsAsync();
            });
        }

        private void HandleSupportReceived(SupportRequestDto req)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () =>
            {
                NotificationService.Push(
                    $"Gọi hỗ trợ — {req.TenBan}",
                    req.NoiDungYeuCau,
                    NotificationKind.Urgent,
                    "support",
                    playSound: true);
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
                NotificationService.Push("Thanh toán hoàn tất", evt.Message, NotificationKind.Success, "tables");
                await RefreshOperationalViewsAsync();
            });
        }

        private void HandleItemOutOfStock(ItemOutOfStockEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                NotificationService.Push("Quầy bar báo hết món", evt.Message, NotificationKind.Urgent, "orders", playSound: true);
            });
        }

        private void HandleLowStock(LowStockAlertDto evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            // Theo vai trò: chỉ Quản lý (Role 1) mới cần nhận cảnh báo tồn kho quản trị
            if (AppSession.CurrentUser?.RoleId != 1) return;

            BeginInvoke(async () =>
            {
                NotificationService.Push("Cảnh báo tồn kho thấp", evt.Message, NotificationKind.Urgent, "inventory");
                await RefreshBadgesAsync();
            });
        }

        private bool _sessionRevokedHandled;

        private void HandleSessionRevoked(SessionRevokedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated || _sessionRevokedHandled) return;
            if (AppSession.CurrentUser?.UserId != evt.MaNV) return;
            _sessionRevokedHandled = true;

            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                await SignalRService.DisconnectAsync();
                string msg = string.IsNullOrWhiteSpace(evt.Reason)
                    ? "Phiên làm việc của bạn đã bị thu hồi. Vui lòng đăng nhập lại."
                    : evt.Reason;
                MessageBox.Show(this, msg, "Phiên làm việc đã kết thúc", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (!IsDisposed) Close();
            });
        }

        private void HandleStaffStatusChanged(StaffStatusChangedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            // Chỉ Quản lý (Role 1) quản lý nhân sự & chấm công
            if (AppSession.CurrentUser?.RoleId != 1) return;

            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                if (evt.MaNV == AppSession.CurrentUser?.UserId)
                {
                    _ = RefreshShiftStateAsync();
                }
                else if (!string.IsNullOrWhiteSpace(evt.EventMessage))
                {
                    NotificationService.Push("Chấm công ca làm", evt.EventMessage, NotificationKind.Info, "staff");
                }
                if (_views.TryGetValue("staff", out var staffView) && staffView is UcAdminStaff ucStaff)
                {
                    ucStaff.ApplyLiveStaffStatus(evt);
                }
            });
        }

        // Sidebar navigation item with vector icon, crisp active pill, left caramel accent bar, focus ring, and red badge counter
        private sealed class NavButton : Control
        {
            private static readonly Font BadgeFont = new("Segoe UI", 8f, FontStyle.Bold);
            private readonly CafeTheme.CafeIconKind? _iconKind;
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

            public NavButton(string text, CafeTheme.CafeIconKind? iconKind = null)
            {
                SetStyle(
                    ControlStyles.SupportsTransparentBackColor |
                    ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.UserPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.Selectable |
                    ControlStyles.ResizeRedraw, true);
                TabStop = true;
                Text = text;
                _iconKind = iconKind;
                Cursor = Cursors.Hand;
                BackColor = Color.Transparent;
                Font = CafeTheme.FontBodyBold(9.5f);
            }

            protected override void OnMouseEnter(EventArgs e) { _isHovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _isHovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
                {
                    OnClick(EventArgs.Empty);
                    e.Handled = true;
                }
                base.OnKeyDown(e);
            }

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
                        g.FillRectangle(accent, 4, 9, 4, Height - 18);
                    }
                }

                if (Focused && ShowFocusCues)
                {
                    var focusRect = new Rectangle(1, 1, Math.Max(2, Width - 3), Math.Max(2, Height - 3));
                    using var fPath = CafeTheme.CreateRoundedPath(focusRect, 9);
                    using var fPen = new Pen(CafeTheme.CaramelAccent, 1.6f);
                    g.DrawPath(fPen, fPath);
                }

                Color contentColor = _isActive ? Color.White : Color.FromArgb(228, 216, 206);
                int textLeft = CafeTheme.Scale(this, 14);
                if (_iconKind.HasValue)
                {
                    int iconSize = CafeTheme.Scale(this, 15);
                    var iconRect = new Rectangle(textLeft, (Height - iconSize) / 2, iconSize, iconSize);
                    CafeTheme.DrawVectorIcon(g, _iconKind.Value, iconRect, _isActive ? CafeTheme.CaramelAccent : contentColor, 1.7f);
                    textLeft = iconRect.Right + CafeTheme.Scale(this, 8);
                }

                int badgeW = _badgeCount > 0
                    ? Math.Max(CafeTheme.Scale(this, 28), TextRenderer.MeasureText(_badgeCount > 99 ? "99+" : _badgeCount.ToString(), BadgeFont, Size, TextFormatFlags.NoPrefix).Width + CafeTheme.Scale(this, 10))
                    : 0;
                int badgeH = CafeTheme.Scale(this, 22);
                int rightMargin = CafeTheme.Scale(this, 8);
                int textRightPad = _badgeCount > 0 ? badgeW + rightMargin + CafeTheme.Scale(this, 6) : CafeTheme.Scale(this, 12);
                var textRect = new Rectangle(textLeft, 0, Math.Max(20, Width - textLeft - textRightPad), Height);
                TextRenderer.DrawText(
                    g,
                    Text,
                    Font,
                    textRect,
                    contentColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                if (_badgeCount > 0)
                {
                    string badgeText = _badgeCount > 99 ? "99+" : _badgeCount.ToString();
                    var badgeRect = new Rectangle(Width - badgeW - rightMargin, (Height - badgeH) / 2, badgeW, badgeH);
                    using var bPath = CafeTheme.CreateRoundedPath(badgeRect, badgeH / 2);
                    using var bBrush = new SolidBrush(CafeTheme.DangerRed);
                    g.FillPath(bBrush, bPath);

                    TextRenderer.DrawText(
                        g,
                        badgeText,
                        BadgeFont,
                        badgeRect,
                        Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }
    }
}
