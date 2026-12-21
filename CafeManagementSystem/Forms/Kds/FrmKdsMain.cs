using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Forms.Staff;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Media;

namespace CafeManagementSystem.Forms.Kds
{
    public class FrmKdsMain : Form
    {
        private FlowLayoutPanel flpQueue = null!;
        private Label lblQueueCount = null!;
        private Label lblClock = null!;
        private System.Windows.Forms.Timer _waitTimer = null!;

        private RoundedButton btnTabBrewing = null!;
        private RoundedButton btnTabPending = null!;
        private bool _showingPendingTab = false;

        private readonly List<KdsOrderCardDto> _brewingOrders = new();
        private readonly List<KdsOrderCardDto> _pendingOrders = new();
        private readonly Dictionary<int, PillBadge> _timerLabels = new();
        private readonly Dictionary<int, RoundedPanel> _timerCards = new();
        private PillBadge badgeConn = null!;
        private RoundedButton btnSound = null!;
        private RoundedButton btnShiftAction = null!;
        private NotificationBellButton btnNotif = null!;
        private NotificationListDrawer pnlNotifDrawer = null!;
        private Label lblUser = null!;
        private readonly bool _openedFromManager;
        private StaffCurrentShiftDto? _shiftState;
        private bool _soundEnabled = true;
        private int _completedSessionCount = 0;
        private bool _sessionRevokedHandled;

        public FrmKdsMain(bool openedFromManager = false)
        {
            _openedFromManager = openedFromManager;
            DoubleBuffered = true;
            BuildUI();

            bool skipShiftCheck = _openedFromManager || (AppSession.CurrentUser?.RoleId == 1);
            Load += async (s, e) =>
            {
                if (skipShiftCheck)
                    await LoadAllKdsDataAsync();
                else
                    await Task.WhenAll(LoadAllKdsDataAsync(), RefreshShiftStateAsync(), NotificationService.LoadHistoryAsync());
            };
            Shown += (s, e) =>
            {
                if (!IsDisposed)
                {
                    Activate();
                    BringToFront();
                }
            };
            SignalRService.OnNewOrderReceived += HandleNewOrderReceived;
            SignalRService.OnOrderPushedToKds += HandleOrderPushed;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnTableTransferred += HandleTableTransferred;
            SignalRService.OnConnectionStateChanged += HandleConnectionChanged;
            SignalRService.OnSessionRevoked += HandleSessionRevoked;
            NotificationService.OnNotificationsChanged += HandleNotificationsChanged;

            FormClosed += (s, e) =>
            {
                SignalRService.OnNewOrderReceived -= HandleNewOrderReceived;
                SignalRService.OnOrderPushedToKds -= HandleOrderPushed;
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
                SignalRService.OnTableTransferred -= HandleTableTransferred;
                SignalRService.OnConnectionStateChanged -= HandleConnectionChanged;
                SignalRService.OnSessionRevoked -= HandleSessionRevoked;
                NotificationService.OnNotificationsChanged -= HandleNotificationsChanged;
                _waitTimer?.Stop();
                _waitTimer?.Dispose();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            Text = "Quầy pha chế — The UIT Coffee";
            ClientSize = new Size(1360, 790);
            MinimumSize = new Size(1160, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // ================= 1. TOP HEADER BAR =================
            var header = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = CafeTheme.EspressoDark };

            var lblTitle = new Label
            {
                Text = "QUẦY PHA CHẾ (KDS)",
                UseMnemonic = false,
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(24, 12),
                AutoSize = false,
                AutoEllipsis = true,
                Height = 28
            };

            bool skipShiftCheck = _openedFromManager || user.RoleId == 1;
            lblUser = new Label
            {
                Text = skipShiftCheck
                    ? $"Quản lý hỗ trợ quầy bar: {user.FullName}  •  Chế độ điều phối KDS"
                    : $"Nhân viên pha chế: {user.FullName}  •  Chưa xác nhận vô ca",
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(24, 44),
                AutoSize = false,
                AutoEllipsis = true,
                Height = 22
            };

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 18, 20, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnLogout = new RoundedButton
            {
                Text = _openedFromManager ? "Đóng KDS" : "Đăng xuất",
                Size = new Size(98, 40),
                Margin = new Padding(8, 0, 0, 0)
            };
            btnLogout.ApplyHeaderGhostStyle(isDanger: true);
            btnLogout.Click += (s, e) => Close();

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(92, 40),
                Margin = new Padding(8, 0, 0, 0)
            };
            btnRefresh.ApplyHeaderGhostStyle();
            btnRefresh.Click += async (s, e) => await LoadAllKdsDataAsync();

            btnSound = new RoundedButton
            {
                Text = "Âm báo: BẬT",
                Size = new Size(106, 40),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.HeaderGhostBg,
                HoverColor = CafeTheme.HeaderGhostHover,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f,
                Font = CafeTheme.FontSmall(8.5f)
            };
            btnSound.Click += (s, e) =>
            {
                _soundEnabled = !_soundEnabled;
                btnSound.Text = _soundEnabled ? "Âm báo: BẬT" : "Âm báo: TẮT";
                btnSound.NormalColor = _soundEnabled ? CafeTheme.HeaderGhostBg : Color.FromArgb(62, 52, 48);
                btnSound.BorderColor = _soundEnabled ? CafeTheme.CaramelAccent : CafeTheme.HeaderGhostBorder;
                btnSound.Invalidate();
            };

            btnNotif = new NotificationBellButton("Thông báo")
            {
                Size = new Size(134, 40),
                Margin = new Padding(8, 0, 0, 0),
                UnreadCount = NotificationService.UnreadCount
            };
            btnNotif.Click += (s, e) => ToggleNotificationDrawer();

            btnShiftAction = new RoundedButton
            {
                Text = "✓ Xác nhận vô ca",
                Size = new Size(152, 40),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(8.8f),
                Visible = !skipShiftCheck
            };
            btnShiftAction.Click += async (s, e) => await OpenShiftDialogAsync();

            lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss"),
                Font = CafeTheme.FontBodyBold(10f),
                ForeColor = Color.FromArgb(235, 225, 215),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(80, 40),
                Margin = new Padding(6, 0, 0, 0)
            };

            badgeConn = new PillBadge
            {
                Text = SignalRService.IsConnected ? "● Đang trực tuyến" : "● Mất kết nối",
                Size = new Size(128, 28),
                Margin = new Padding(0, 6, 4, 0)
            };
            badgeConn.ApplyTone(SignalRService.IsConnected ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Warning);

            var rightControls = new List<Control> { btnLogout, btnRefresh, btnSound, btnNotif };
            if (!skipShiftCheck)
                rightControls.Add(btnShiftAction);
            rightControls.Add(lblClock);
            rightControls.Add(badgeConn);
            hdrRight.Controls.AddRange(rightControls.ToArray());
            header.Controls.AddRange(new Control[] { lblTitle, lblUser, hdrRight });

            void LayoutHeaderTitles()
            {
                int availW = Math.Max(160, header.ClientSize.Width - hdrRight.Width - 36);
                lblTitle.Width = availW;
                lblUser.Width = availW;
            }
            header.Layout += (s, e) => LayoutHeaderTitles();
            header.Resize += (s, e) => LayoutHeaderTitles();

            // ================= 2. TAB & STATUS BAR =================
            var statusBar = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = Color.White };
            statusBar.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, statusBar.Height - 1, statusBar.Width, statusBar.Height - 1);
            };

            var flpLeftBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(22, 9, 8, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            btnTabBrewing = AdminUiHelper.CreateTabButton("1. Đang pha chế (0)", true);
            btnTabBrewing.Size = new Size(210, 38);
            btnTabBrewing.Margin = new Padding(0, 0, 10, 0);
            btnTabBrewing.Click += (s, e) => SwitchTab(pendingTab: false);

            btnTabPending = AdminUiHelper.CreateTabButton("2. Chờ duyệt (0)", false);
            btnTabPending.Size = new Size(195, 38);
            btnTabPending.Margin = new Padding(0, 0, 22, 0);
            btnTabPending.Click += (s, e) => SwitchTab(pendingTab: true);

            flpLeftBar.Controls.Add(btnTabBrewing);
            flpLeftBar.Controls.Add(btnTabPending);
            flpLeftBar.Controls.Add(CreateLegendBadge("Đúng tiến độ", CafeTheme.SuccessGreen));
            flpLeftBar.Controls.Add(CreateLegendBadge("Sắp đến hạn", CafeTheme.WarningAmber));
            flpLeftBar.Controls.Add(CreateLegendBadge("Quá thời gian dự kiến", CafeTheme.DangerRed));

            lblQueueCount = new Label
            {
                Text = "Đang tải hàng đợi...",
                Font = CafeTheme.FontBodyBold(9.8f),
                ForeColor = CafeTheme.CoffeePrimary,
                TextAlign = ContentAlignment.MiddleRight,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                UseMnemonic = false,
                Padding = new Padding(8, 0, 24, 0)
            };

            statusBar.Controls.Add(lblQueueCount);
            statusBar.Controls.Add(flpLeftBar);
            lblQueueCount.BringToFront();

            // ================= 3. QUEUE CARDS =================
            flpQueue = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(22, 18, 22, 18),
                BackColor = CafeTheme.CreamBg
            };

            pnlNotifDrawer = new NotificationListDrawer(tab =>
            {
                if (tab == "pending") SwitchTab(pendingTab: true);
                else if (tab == "brewing") SwitchTab(pendingTab: false);
            }, anchorToggle: btnNotif);
            pnlNotifDrawer.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            Controls.Add(flpQueue);
            Controls.Add(statusBar);
            Controls.Add(header);
            Controls.Add(pnlNotifDrawer);
            pnlNotifDrawer.BringToFront();

            Resize += (s, e) => PositionNotifDrawer();
            PositionNotifDrawer();

            _waitTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _waitTimer.Tick += (s, e) => RefreshWaitTimers();
            _waitTimer.Start();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void SwitchTab(bool pendingTab)
        {
            _showingPendingTab = pendingTab;
            AdminUiHelper.SetTabButtonState(btnTabBrewing, !pendingTab);
            AdminUiHelper.SetTabButtonState(btnTabPending, pendingTab);
            RenderQueue();
        }

        private Panel CreateLegendBadge(string text, Color color)
        {
            var p = new Panel { AutoSize = true, Height = 30, Margin = new Padding(0, 6, 16, 0), BackColor = Color.Transparent };
            var dot = new Panel { Location = new Point(0, 6), Size = new Size(12, 12), BackColor = color };
            var lbl = new Label
            {
                Text = text,
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(17, 3),
                AutoSize = true
            };
            p.Controls.AddRange(new Control[] { dot, lbl });
            return p;
        }

        private void PositionNotifDrawer()
        {
            if (pnlNotifDrawer == null || IsDisposed) return;
            int w = Math.Min(420, Math.Max(320, ClientSize.Width - 40));
            int h = Math.Min(500, Math.Max(280, ClientSize.Height - 110));
            pnlNotifDrawer.Size = new Size(w, h);
            pnlNotifDrawer.Location = new Point(ClientSize.Width - w - 18, 82);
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

        private async Task RefreshShiftStateAsync()
        {
            var res = await ApiService.GetAsync<StaffCurrentShiftDto>("api/shifts/current");
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success || res.Data == null) return;

            _shiftState = res.Data;
            var user = AppSession.CurrentUser!;
            if (_shiftState.IsInShift && _shiftState.ActiveShift != null)
            {
                btnShiftAction.Text = $"● Tan ca ({_shiftState.ActiveShift.ThoiGianCheckIn:HH:mm})";
                btnShiftAction.NormalColor = CafeTheme.WarningAmber;
                btnShiftAction.HoverColor = Color.FromArgb(185, 108, 32);
                lblUser.Text = $"Nhân viên pha chế: {user.FullName}  •  Đang trong {_shiftState.ActiveShift.TenCa} (vào {_shiftState.ActiveShift.ThoiGianCheckIn:HH:mm})";
            }
            else
            {
                btnShiftAction.Text = "✓ Xác nhận vô ca";
                btnShiftAction.NormalColor = CafeTheme.SuccessGreen;
                btnShiftAction.HoverColor = CafeTheme.SuccessHover;
                lblUser.Text = $"Nhân viên pha chế: {user.FullName}  •  Chưa xác nhận vô ca";
            }
            btnShiftAction.Invalidate();
        }

        private async Task OpenShiftDialogAsync()
        {
            await RefreshShiftStateAsync();
            if (_shiftState == null || IsDisposed) return;

            using var dlg = new FrmShiftCheckInDialog(_shiftState, isCheckOut: _shiftState.IsInShift);
            if (dlg.ShowDialog(this) == DialogResult.OK)
                await RefreshShiftStateAsync();
        }

        private async Task LoadAllKdsDataAsync()
        {
            var tQueue = ApiService.GetAsync<List<KdsOrderCardDto>>("api/kds/queue");
            var tPending = ApiService.GetAsync<List<KdsOrderCardDto>>("api/kds/pending");
            await Task.WhenAll(tQueue, tPending);

            if (IsDisposed || !IsHandleCreated) return;

            var qRes = tQueue.Result;
            var pRes = tPending.Result;

            if (!qRes.Success || qRes.Data == null)
            {
                NotificationService.Push("Lỗi tải hàng đợi KDS", qRes.Message, NotificationKind.Warning);
                return;
            }

            _brewingOrders.Clear();
            _brewingOrders.AddRange(qRes.Data.OrderBy(o => o.NgayLap).ThenBy(o => o.MaHD));

            _pendingOrders.Clear();
            if (pRes.Success && pRes.Data != null)
                _pendingOrders.AddRange(pRes.Data.OrderBy(o => o.NgayLap).ThenBy(o => o.MaHD));

            RenderQueue();
        }

        private void HandleNewOrderReceived(OrderDto order)
        {
            if (!IsHandleCreated || IsDisposed) return;

            BeginInvoke(() =>
            {
                if (_pendingOrders.All(x => x.MaHD != order.MaHD))
                {
                    _pendingOrders.Add(ToCardDto(order));
                    var sorted = _pendingOrders.OrderBy(o => o.NgayLap).ThenBy(o => o.MaHD).ToList();
                    _pendingOrders.Clear();
                    _pendingOrders.AddRange(sorted);
                    if (_soundEnabled) SystemSounds.Beep.Play();
                    NotificationService.Push(
                        $"Đơn mới chờ duyệt #{order.MaHD}",
                        $"{order.TenBan} • {order.Items.Sum(i => i.SoLuong)} món chờ xác nhận.",
                        NotificationKind.Warning,
                        "pending");
                    RenderQueue();
                }
            });
        }

        private void HandleOrderPushed(OrderDto order)
        {
            if (!IsHandleCreated || IsDisposed) return;

            BeginInvoke(() =>
            {
                _pendingOrders.RemoveAll(x => x.MaHD == order.MaHD);
                if (_brewingOrders.All(x => x.MaHD != order.MaHD))
                {
                    _brewingOrders.Add(ToCardDto(order));
                    var sorted = _brewingOrders.OrderBy(o => o.NgayLap).ThenBy(o => o.MaHD).ToList();
                    _brewingOrders.Clear();
                    _brewingOrders.AddRange(sorted);
                    if (_soundEnabled) SystemSounds.Beep.Play();
                    NotificationService.Push(
                        $"Đơn mới cần pha #{order.MaHD}",
                        $"{order.TenBan} • {order.Items.Sum(i => i.SoLuong)} món (dự kiến ~{order.ThoiGianDuKienPhut} phút).",
                        NotificationKind.Info,
                        "brewing");
                }
                RenderQueue();
            });
        }

        private void HandleTableTransferred(TableTransferredEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;

            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                bool changed = false;

                foreach (var card in _brewingOrders.Concat(_pendingOrders))
                {
                    if (card.MaBan == evt.FromMaBan)
                    {
                        card.MaBan = evt.ToMaBan;
                        card.TenBan = evt.ToTenBan;
                        changed = true;
                    }
                }

                if (changed)
                {
                    NotificationService.Push(
                        evt.IsMerge ? "Đổi bàn (Gộp bàn)" : "Đổi bàn (Chuyển bàn)",
                        $"Đơn đang pha đã chuyển từ {evt.FromTenBan} sang {evt.ToTenBan}.",
                        NotificationKind.Info,
                        "brewing");
                    RenderQueue();
                }
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;

            BeginInvoke(async () =>
            {
                if (IsDisposed) return;

                if (evt.RequiresRefresh)
                {
                    await LoadAllKdsDataAsync();
                    return;
                }

                // Nếu Quản lý đã thanh toán trước khi Barista pha xong -> cập nhật nhãn "ĐÃ THANH TOÁN" chứ KHÔNG xóa thẻ!
                if (evt.TrangThaiDon == OrderStatus.DaThanhToan && !evt.DaPhaCheXong)
                {
                    var card = _brewingOrders.FirstOrDefault(x => x.MaHD == evt.MaHD);
                    if (card != null)
                    {
                        card.DaThanhToan = true;
                        card.TrangThaiDon = OrderStatus.DaThanhToan;
                        RenderQueue();
                    }
                    else
                    {
                        await LoadAllKdsDataAsync();
                    }
                    return;
                }

                // Cập nhật ETA trực tiếp nếu có
                if (evt.ThoiGianDuKienPhut.HasValue && !evt.DaPhaCheXong && evt.TrangThaiDon != OrderStatus.DaHuy)
                {
                    var target = _brewingOrders.FirstOrDefault(x => x.MaHD == evt.MaHD)
                                 ?? _pendingOrders.FirstOrDefault(x => x.MaHD == evt.MaHD);
                    if (target != null)
                    {
                        target.ThoiGianDuKienPhut = evt.ThoiGianDuKienPhut.Value;
                        target.ThoiGianDuKienXong = evt.ThoiGianDuKienXong ?? target.NgayLap.AddMinutes(evt.ThoiGianDuKienPhut.Value);
                        RenderQueue();
                        return;
                    }
                }

                if (evt.TrangThaiDon == OrderStatus.DangPhaChe && !evt.DaPhaCheXong)
                {
                    _pendingOrders.RemoveAll(x => x.MaHD == evt.MaHD);
                    if (_brewingOrders.All(x => x.MaHD != evt.MaHD))
                        await LoadAllKdsDataAsync();
                    else
                        RenderQueue();
                    return;
                }

                // Đã hoàn thành pha chế hoặc đã hủy -> gỡ khỏi cả 2 danh sách
                int removed = _brewingOrders.RemoveAll(x => x.MaHD == evt.MaHD)
                              + _pendingOrders.RemoveAll(x => x.MaHD == evt.MaHD);
                if (removed > 0)
                {
                    if (evt.TrangThaiDon == OrderStatus.DaHuy)
                        NotificationService.Push($"Đã hủy đơn #{evt.MaHD}", evt.Message, NotificationKind.Warning);
                    RenderQueue();
                }
            });
        }

        private static KdsOrderCardDto ToCardDto(OrderDto order) => new()
        {
            MaHD = order.MaHD,
            NgayLap = order.NgayLap,
            MaBan = order.MaBan,
            TenBan = order.TenBan,
            LoaiDon = order.LoaiDon,
            TenKH = order.TenKH,
            TrangThaiDon = order.TrangThaiDon,
            ThoiGianDuKienPhut = order.ThoiGianDuKienPhut > 0 ? order.ThoiGianDuKienPhut : 5,
            ThoiGianDuKienXong = order.ThoiGianDuKienXong ?? order.NgayLap.AddMinutes(order.ThoiGianDuKienPhut > 0 ? order.ThoiGianDuKienPhut : 5),
            DaThanhToan = order.TrangThaiDon == OrderStatus.DaThanhToan,
            DaPhaCheXong = order.DaPhaCheXong,
            Items = order.Items
        };

        private void RenderQueue()
        {
            btnTabBrewing.Text = $"1. Đang pha chế ({_brewingOrders.Count})";
            btnTabPending.Text = $"2. Chờ duyệt ({_pendingOrders.Count})";

            var currentList = _showingPendingTab ? _pendingOrders : _brewingOrders;

            flpQueue.SuspendLayout();
            while (flpQueue.Controls.Count > 0)
            {
                var old = flpQueue.Controls[0];
                flpQueue.Controls.RemoveAt(0);
                old.Dispose();
            }
            _timerLabels.Clear();
            _timerCards.Clear();

            lblQueueCount.Text = $"Đang pha: {_brewingOrders.Count}  •  Chờ duyệt: {_pendingOrders.Count}  •  Đã xong phiên này: {_completedSessionCount}";

            if (currentList.Count == 0)
            {
                var emptyCard = new RoundedPanel
                {
                    Size = new Size(560, 150),
                    Margin = new Padding(12),
                    BorderRadius = 14,
                    FillColor = Color.White,
                    BorderColor = CafeTheme.BorderNormal
                };
                emptyCard.Controls.Add(new Label
                {
                    Text = _showingPendingTab
                        ? "Hiện không có đơn nào chờ duyệt.\nKhi Khách gửi đơn mới, bạn có thể duyệt trực tiếp hoặc báo hết món tại đây!"
                        : "Hiện chưa có đơn nào trong hàng đợi pha chế.\nĐơn mới khi Quầy hoặc Barista duyệt sẽ tự động xuất hiện tại đây!",
                    Font = CafeTheme.FontSubHeading(10.8f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(24, 40),
                    Size = new Size(512, 72)
                });
                flpQueue.Controls.Add(emptyCard);
            }
            else
            {
                for (int i = 0; i < currentList.Count; i++)
                {
                    flpQueue.Controls.Add(CreateOrderCard(currentList[i], i + 1, isPendingCard: _showingPendingTab));
                }
            }

            flpQueue.ResumeLayout();
        }

        private Control CreateOrderCard(KdsOrderCardDto order, int queuePos, bool isPendingCard)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            int etaMins = order.ThoiGianDuKienPhut > 0 ? order.ThoiGianDuKienPhut : 5;
            DateTime readyAt = order.ThoiGianDuKienXong ?? order.NgayLap.AddMinutes(etaMins);
            var waitTone = isPendingCard ? CafeTheme.SemanticTone.Warning : GetWaitTone(order.NgayLap, etaMins);
            Color waitColor = GetToneAccentColor(waitTone);

            int cardW = S(424);
            int pad = S(16);
            int innerW = cardW - pad * 2;

            var itemFont = CafeTheme.FontBodyBold(10.2f);
            var noteFont = CafeTheme.FontSmall(8.8f);
            var measuredItems = new List<(OrderItemDto Item, int TitleH, int NoteH)>();
            int itemsHeight = 0;

            foreach (var item in order.Items)
            {
                string titleText = $"• {item.TenMon}   x{item.SoLuong}";
                int titleH = Math.Max(S(26), TextRenderer.MeasureText(titleText, itemFont, new Size(innerW, 0), TextFormatFlags.WordBreak).Height + S(4));
                int noteH = 0;
                if (!string.IsNullOrWhiteSpace(item.GhiChu))
                {
                    noteH = Math.Max(S(24), TextRenderer.MeasureText($"   {item.GhiChu}", noteFont, new Size(innerW - S(4), 0), TextFormatFlags.WordBreak).Height + S(4));
                }
                measuredItems.Add((item, titleH, noteH));
                itemsHeight += titleH + noteH + S(6);
            }

            int paidBannerH = (!isPendingCard && order.DaThanhToan) ? S(30) : 0;
            int cardH = Math.Max(S(292), S(194) + paidBannerH + itemsHeight);

            var card = new RoundedPanel
            {
                Size = new Size(cardW, cardH),
                Margin = new Padding(0, 0, S(16), S(16)),
                BorderRadius = S(14),
                FillColor = Color.White,
                BorderColor = order.DaThanhToan ? CafeTheme.SuccessGreen : CafeTheme.BorderNormal,
                BorderThickness = order.DaThanhToan ? 1.8f : 1.2f,
                TopAccentColor = waitColor,
                TopAccentHeight = S(9)
            };
            _timerCards[order.MaHD] = card;

            bool isTakeaway = order.LoaiDon == OrderTypes.MangVe || !order.MaBan.HasValue;
            string placeLabel = isTakeaway ? "MANG VỀ" : order.TenBan;

            var lblHeader = new Label
            {
                Text = $"#{queuePos}  •  {placeLabel} (Đơn #{order.MaHD})",
                Font = CafeTheme.FontHeading(11.8f),
                ForeColor = isTakeaway ? CafeTheme.CoffeePrimary : CafeTheme.EspressoDark,
                Location = new Point(pad, S(18)),
                Size = new Size(innerW - S(106), S(28)),
                AutoEllipsis = true
            };

            var lblTimer = new PillBadge
            {
                Text = FormatElapsed(order.NgayLap),
                Font = CafeTheme.FontBodyBold(9.5f),
                Location = new Point(cardW - pad - S(98), S(18)),
                Size = new Size(S(98), S(28))
            };
            lblTimer.ApplyTone(waitTone);
            _timerLabels[order.MaHD] = lblTimer;

            var lblMeta = new Label
            {
                Text = $"Nhận lúc {order.NgayLap:HH:mm:ss}  •  Khách: {order.TenKH ?? "Khách lẻ"}",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(pad, S(48)),
                Size = new Size(innerW, S(22))
            };

            // Hàng thời gian dự kiến (ETA) + nút +5p
            var lblEta = new Label
            {
                Text = $"Dự kiến: ~{etaMins} phút (xong ~{readyAt:HH:mm})",
                Font = CafeTheme.FontBodyBold(8.9f),
                ForeColor = CafeTheme.InfoBlue,
                Location = new Point(pad, S(72)),
                Size = new Size(innerW - S(72), S(24))
            };

            var btnPlus5 = new RoundedButton
            {
                Text = "+5p",
                Location = new Point(cardW - pad - S(62), S(69)),
                Size = new Size(S(62), S(26)),
                BorderRadius = S(6),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.BorderNormal,
                ForeColor = CafeTheme.EspressoDark,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Font = CafeTheme.FontSmall(8.2f)
            };
            btnPlus5.Click += async (s, e) => await ExtendEtaAsync(order, etaMins + 5, btnPlus5);

            card.Controls.AddRange(new Control[] { lblHeader, lblTimer, lblMeta, lblEta, btnPlus5 });

            int curY = S(100);
            if (!isPendingCard && order.DaThanhToan)
            {
                var badgePaid = new PillBadge
                {
                    Text = "KHÁCH ĐÃ THANH TOÁN — CẦN HOÀN TẤT PHA CHẾ",
                    Font = CafeTheme.FontSmall(8.2f),
                    Location = new Point(pad, curY),
                    Size = new Size(innerW, S(24))
                };
                badgePaid.ApplyTone(CafeTheme.SemanticTone.Success);
                card.Controls.Add(badgePaid);
                curY += paidBannerH;
            }

            var divider = new Panel { Location = new Point(pad, curY), Size = new Size(innerW, 1), BackColor = CafeTheme.BorderNormal };
            card.Controls.Add(divider);

            int iy = curY + S(10);
            foreach (var (item, titleH, noteH) in measuredItems)
            {
                card.Controls.Add(new Label
                {
                    Text = $"• {item.TenMon}   x{item.SoLuong}",
                    Font = itemFont,
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(pad, iy),
                    Size = new Size(innerW, titleH)
                });
                iy += titleH;

                if (noteH > 0)
                {
                    card.Controls.Add(new Label
                    {
                        Text = $"   {item.GhiChu}",
                        Font = noteFont,
                        ForeColor = CafeTheme.CoffeePrimary,
                        Location = new Point(pad + S(2), iy),
                        Size = new Size(innerW - S(2), noteH)
                    });
                    iy += noteH;
                }
                iy += S(6);
            }

            int btnY = cardH - S(56);
            if (isPendingCard)
            {
                int gap = S(8);
                int btnApproveW = S(156);
                int btnRejectW = S(96);
                int btnOutW = innerW - btnApproveW - btnRejectW - gap * 2;

                var btnApprove = new RoundedButton
                {
                    Text = "DUYỆT & PHA",
                    Location = new Point(pad, btnY),
                    Size = new Size(btnApproveW, S(42)),
                    BorderRadius = S(9),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    Font = CafeTheme.FontBodyBold(9.2f)
                };
                btnApprove.Click += async (s, e) => await ApprovePendingOrderAsync(order, btnApprove);

                var btnReject = new RoundedButton
                {
                    Text = "HỦY ĐƠN",
                    Location = new Point(pad + btnApproveW + gap, btnY),
                    Size = new Size(btnRejectW, S(42)),
                    BorderRadius = S(9),
                    NormalColor = CafeTheme.EspressoMid,
                    HoverColor = CafeTheme.EspressoDark,
                    Font = CafeTheme.FontBodyBold(8.8f)
                };
                btnReject.Click += async (s, e) => await RejectPendingOrderAsync(order, btnReject);

                var btnOut = new RoundedButton
                {
                    Text = "BÁO HẾT MÓN",
                    Location = new Point(cardW - pad - btnOutW, btnY),
                    Size = new Size(btnOutW, S(42)),
                    BorderRadius = S(9),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48),
                    Font = CafeTheme.FontBodyBold(8.6f)
                };
                btnOut.Click += async (s, e) => await ReportOutOfStockFromCardAsync(order, btnOut);

                card.Controls.AddRange(new Control[] { btnApprove, btnReject, btnOut });
            }
            else
            {
                int btnOutW = S(136);
                int btnDoneW = innerW - btnOutW - S(10);

                var btnComplete = new RoundedButton
                {
                    Text = "HOÀN THÀNH PHA CHẾ",
                    Location = new Point(pad, btnY),
                    Size = new Size(btnDoneW, S(42)),
                    BorderRadius = S(9),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnComplete.Click += async (s, e) => await CompleteOrderAsync(order, btnComplete);

                var btnOut = new RoundedButton
                {
                    Text = "BÁO HẾT & HỦY",
                    Location = new Point(cardW - pad - btnOutW, btnY),
                    Size = new Size(btnOutW, S(42)),
                    BorderRadius = S(9),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48),
                    Font = CafeTheme.FontBodyBold(8.8f)
                };
                btnOut.Click += async (s, e) => await ReportOutOfStockFromCardAsync(order, btnOut);

                card.Controls.AddRange(new Control[] { btnComplete, btnOut });
            }

            return card;
        }

        private async Task ApprovePendingOrderAsync(KdsOrderCardDto order, RoundedButton btn)
        {
            btn.Enabled = false;
            btn.Text = "Đang duyệt...";
            try
            {
                var res = await ApiService.PostAsync<ApproveOrderRequest, OrderApprovalResultDto>(
                    $"api/orders/approve/{order.MaHD}",
                    new ApproveOrderRequest { MaNV = AppSession.CurrentUser?.UserId });

                if (!res.Success)
                {
                    NotificationService.Push("Không thể duyệt đơn", res.Message, NotificationKind.Warning, "pending");
                    await LoadAllKdsDataAsync();
                    return;
                }

                NotificationService.Push($"Đã duyệt đơn #{order.MaHD}", $"Đã chuyển đơn #{order.MaHD} ({order.TenBan}) sang pha chế.", NotificationKind.Success, "brewing");
                await LoadAllKdsDataAsync();
                SwitchTab(pendingTab: false);
            }
            finally
            {
                if (!btn.IsDisposed) btn.Enabled = true;
            }
        }

        private async Task RejectPendingOrderAsync(KdsOrderCardDto order, RoundedButton btn)
        {
            if (MessageBox.Show(this, $"Từ chối và hủy đơn #{order.MaHD} ({order.TenBan})?", "Xác nhận hủy đơn",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            btn.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<RejectOrderRequest, string>(
                    $"api/orders/reject/{order.MaHD}",
                    new RejectOrderRequest
                    {
                        MaNV = AppSession.CurrentUser?.UserId,
                        LyDo = "Pha chế từ chối đơn (tạm không thể phục vụ)"
                    });

                NotificationService.Push(
                    res.Success ? $"Đã hủy đơn #{order.MaHD}" : "Không thể hủy đơn",
                    res.Message,
                    res.Success ? NotificationKind.Info : NotificationKind.Warning,
                    "pending");
                await LoadAllKdsDataAsync();
            }
            finally
            {
                if (!btn.IsDisposed) btn.Enabled = true;
            }
        }

        private async Task ExtendEtaAsync(KdsOrderCardDto order, int newMinutes, RoundedButton btn)
        {
            btn.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<UpdateOrderEtaRequest, OrderStatusChangedEvent>(
                    $"api/kds/eta/{order.MaHD}",
                    new UpdateOrderEtaRequest { ThoiGianDuKienPhut = newMinutes });

                if (!res.Success)
                {
                    NotificationService.Push("Không thể cập nhật ETA", res.Message, NotificationKind.Warning);
                    return;
                }

                order.ThoiGianDuKienPhut = newMinutes;
                order.ThoiGianDuKienXong = order.NgayLap.AddMinutes(newMinutes);
                NotificationService.Push($"Gia hạn đơn #{order.MaHD}", $"Đã cập nhật thời gian dự kiến lên ~{newMinutes} phút.", NotificationKind.Info);
                RenderQueue();
            }
            finally
            {
                if (!btn.IsDisposed) btn.Enabled = true;
            }
        }

        private async Task CompleteOrderAsync(KdsOrderCardDto order, RoundedButton btn)
        {
            btn.Enabled = false;
            btn.Text = "Đang xử lý...";
            try
            {
                var res = await ApiService.PostAsync<object, OrderStatusChangedEvent>($"api/kds/complete/{order.MaHD}", new { });
                if (!res.Success)
                {
                    NotificationService.Push("Không thể hoàn thành đơn", res.Message, NotificationKind.Warning);
                    await LoadAllKdsDataAsync();
                    return;
                }

                _completedSessionCount++;
                _brewingOrders.RemoveAll(o => o.MaHD == order.MaHD);
                NotificationService.Push($"Hoàn thành đơn #{order.MaHD}", $"Đã pha chế xong đơn #{order.MaHD} ({order.TenBan}).", NotificationKind.Success);
                RenderQueue();
            }
            catch
            {
                if (!btn.IsDisposed)
                {
                    btn.Enabled = true;
                    btn.Text = "HOÀN THÀNH PHA CHẾ";
                }
            }
        }

        private async Task ReportOutOfStockFromCardAsync(KdsOrderCardDto order, RoundedButton btnOut)
        {
            var distinctItems = order.Items
                .GroupBy(i => i.MaMon)
                .Select(g => g.First())
                .ToList();

            if (distinctItems.Count == 0) return;

            int selectedMaMon;
            string selectedTenMon;

            if (distinctItems.Count == 1)
            {
                selectedMaMon = distinctItems[0].MaMon;
                selectedTenMon = distinctItems[0].TenMon;
                var confirm = MessageBox.Show(
                    this,
                    $"Xác nhận báo hết món '{selectedTenMon}'?\n\n" +
                    "Hệ thống sẽ:\n" +
                    "• Cập nhật thực đơn sang Hết hàng (ẩn khỏi máy Khách)\n" +
                    "• Gỡ món hết khỏi các đơn nhiều món (chỉ hủy hẳn nếu đơn chỉ có món này) & hoàn kho chính xác\n" +
                    "• Cảnh báo khẩn tới Quầy nếu có đơn đã thanh toán đang chờ pha chế chứa món này.",
                    "Xác nhận báo hết món",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }
            else
            {
                using var picker = new FrmPickOutOfStockItem(distinctItems);
                if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedItem == null) return;
                selectedMaMon = picker.SelectedItem.MaMon;
                selectedTenMon = picker.SelectedItem.TenMon;
            }

            btnOut.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<ReportOutOfStockRequest, ItemOutOfStockEvent>(
                    $"api/kds/out-of-stock/{selectedMaMon}",
                    new ReportOutOfStockRequest
                    {
                        MaMon = selectedMaMon,
                        MaNV = AppSession.CurrentUser?.UserId,
                        LyDo = $"Báo hết từ KDS (Đơn #{order.MaHD} - {order.TenBan})"
                    });

                NotificationService.Push(
                    res.Success ? $"Đã báo hết '{selectedTenMon}'" : "Lỗi báo hết món",
                    res.Message,
                    res.Success ? NotificationKind.Warning : NotificationKind.Urgent);

                await LoadAllKdsDataAsync();
            }
            finally
            {
                if (!btnOut.IsDisposed)
                    btnOut.Enabled = true;
            }
        }

        private void HandleSessionRevoked(SessionRevokedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated || _sessionRevokedHandled) return;
            if (AppSession.CurrentUser?.UserId != evt.MaNV) return;
            _sessionRevokedHandled = true;

            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                if (!_openedFromManager)
                    await SignalRService.DisconnectAsync();
                string msg = string.IsNullOrWhiteSpace(evt.Reason)
                    ? "Phiên làm việc của bạn đã bị thu hồi. Vui lòng đăng nhập lại."
                    : evt.Reason;
                MessageBox.Show(this, msg, "Phiên làm việc đã kết thúc", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (!IsDisposed) Close();
            });
        }

        private void HandleConnectionChanged(bool connected, string msg)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                badgeConn.Text = $"● {msg}";
                badgeConn.ApplyTone(connected ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Warning);
            });
        }

        private void RefreshWaitTimers()
        {
            if (IsDisposed) return;
            lblClock.Text = DateTime.Now.ToString("HH:mm:ss");

            var activeList = _showingPendingTab ? _pendingOrders : _brewingOrders;
            foreach (var order in activeList)
            {
                int etaMins = order.ThoiGianDuKienPhut > 0 ? order.ThoiGianDuKienPhut : 5;
                var tone = _showingPendingTab ? CafeTheme.SemanticTone.Warning : GetWaitTone(order.NgayLap, etaMins);
                Color c = GetToneAccentColor(tone);
                if (_timerLabels.TryGetValue(order.MaHD, out var lbl))
                {
                    lbl.Text = FormatElapsed(order.NgayLap);
                    lbl.ApplyTone(tone);
                }
                if (_timerCards.TryGetValue(order.MaHD, out var card))
                {
                    if (card.TopAccentColor != c)
                    {
                        card.TopAccentColor = c;
                        card.Invalidate();
                    }
                }
            }
        }

        private static CafeTheme.SemanticTone GetWaitTone(DateTime createdAt, int etaMinutes)
        {
            double mins = (DateTime.Now - createdAt).TotalMinutes;
            if (mins >= etaMinutes) return CafeTheme.SemanticTone.Danger;
            if (mins >= etaMinutes * 0.75) return CafeTheme.SemanticTone.Warning;
            return CafeTheme.SemanticTone.Success;
        }

        private static Color GetToneAccentColor(CafeTheme.SemanticTone tone) => tone switch
        {
            CafeTheme.SemanticTone.Danger => CafeTheme.DangerRed,
            CafeTheme.SemanticTone.Warning => CafeTheme.WarningAmber,
            _ => CafeTheme.SuccessGreen
        };

        private static string FormatElapsed(DateTime createdAt)
        {
            var elapsed = DateTime.Now - createdAt;
            if (elapsed.TotalSeconds < 0) elapsed = TimeSpan.Zero;
            return $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
        }

        // Dialog chọn nhanh món hết hàng khi đơn có nhiều món
        private sealed class FrmPickOutOfStockItem : Form
        {
            public OrderItemDto? SelectedItem { get; private set; }

            public FrmPickOutOfStockItem(List<OrderItemDto> items)
            {
                DoubleBuffered = true;
                SuspendLayout();

                Text = "Chọn món báo hết hàng & tự hủy";
                ClientSize = new Size(440, 315);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = CafeTheme.CreamBg;
                Font = CafeTheme.FontBody(10f);

                var lbl = new Label
                {
                    Text = "Chọn món hết hàng (hệ thống sẽ gỡ món hết khỏi đơn nhiều món, chỉ hủy đơn nếu chỉ có món này & cảnh báo đơn đã thanh toán):",
                    Font = CafeTheme.FontBodyBold(9.2f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(20, 14),
                    Size = new Size(400, 42),
                    UseMnemonic = false
                };

                var list = new ListBox
                {
                    Location = new Point(20, 62),
                    Size = new Size(400, 166),
                    Font = CafeTheme.FontBody(10.5f),
                    DisplayMember = nameof(OrderItemDto.TenMon)
                };
                foreach (var it in items) list.Items.Add(it);
                if (list.Items.Count > 0) list.SelectedIndex = 0;

                var btnOk = new RoundedButton
                {
                    Text = "Báo hết & Tự động hủy",
                    Location = new Point(20, 246),
                    Size = new Size(220, 42),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48)
                };
                btnOk.Click += (s, e) =>
                {
                    SelectedItem = list.SelectedItem as OrderItemDto;
                    if (SelectedItem != null)
                    {
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                };

                var btnCancel = new RoundedButton
                {
                    Text = "Hủy",
                    Location = new Point(252, 246),
                    Size = new Size(168, 42),
                    NormalColor = CafeTheme.EspressoMid,
                    HoverColor = CafeTheme.CoffeePrimary
                };
                btnCancel.Click += (s, e) => Close();

                Controls.AddRange(new Control[] { lbl, list, btnOk, btnCancel });

                AutoScaleDimensions = new SizeF(96F, 96F);
                AutoScaleMode = AutoScaleMode.Dpi;
                ResumeLayout(false);
                PerformLayout();
            }
        }
    }
}
