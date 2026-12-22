using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmTableSelection : Form
    {
        private static readonly Font TableBadgeFont = new("Segoe UI Semibold", 8.2f, FontStyle.Bold);
        private FlowLayoutPanel flpTables = null!;
        private Label lblStatusCount = null!;
        private NotificationBellButton btnNotif = null!;
        private NotificationListDrawer pnlNotifDrawer = null!;
        private RoundedButton btnTakeaway = null!;
        private List<TableDto> _tables = new();
        private readonly bool _allowAutoResume;
        private bool _autoResumeChecked;
        private bool _isSelectingTable;

        public TableDto? SelectedTable { get; private set; }
        public bool IsTakeawaySelected { get; private set; }
        public bool StartOnTrackingTab { get; private set; }

        public FrmTableSelection(bool allowAutoResume = true)
        {
            _allowAutoResume = allowAutoResume;
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await OnFormLoadedAsync();
            Shown += (s, e) =>
            {
                if (!IsDisposed)
                {
                    Activate();
                    BringToFront();
                }
            };
            SignalRService.OnTableStatusChanged += HandleTableChanged;
            NotificationService.OnNotificationsChanged += HandleNotificationsChanged;
            FormClosed += (s, e) =>
            {
                SignalRService.OnTableStatusChanged -= HandleTableChanged;
                NotificationService.OnNotificationsChanged -= HandleNotificationsChanged;
            };
        }

        private async Task OnFormLoadedAsync()
        {
            await Task.WhenAll(LoadTablesAsync(), NotificationService.LoadHistoryAsync());
            if (IsDisposed || !IsHandleCreated) return;

            // Nếu khách hàng vừa đăng nhập lại mà đã có bàn đang phục vụ/chờ thanh toán -> tự động quay lại bàn đó ở tab Theo dõi đơn
            if (_allowAutoResume && !_autoResumeChecked && AppSession.CurrentUser != null)
            {
                _autoResumeChecked = true;
                var ownTable = _tables.FirstOrDefault(t =>
                    t.TrangThai != TableStatus.Trong &&
                    t.ActiveCustomerId == AppSession.CurrentUser.UserId);

                if (ownTable != null)
                {
                    EnterTable(ownTable, startOnTrackingTab: true);
                }
            }
        }

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            Text = "Chọn bàn — The UIT Coffee";
            ClientSize = new Size(980, 650);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(860, 560);
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // Header bar Espresso
            var header = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = CafeTheme.EspressoDark };

            var lblTitle = new Label
            {
                Text = "CHỌN BÀN ĐANG NGỒI",
                Font = CafeTheme.FontHeading(15.5f),
                ForeColor = Color.White,
                Location = new Point(28, 13),
                AutoSize = true
            };

            var lblUser = new Label
            {
                Text = $"Xin chào, {user.FullName}  •  Hạng: {user.HangThanhVien ?? "Thành viên"}  •  Điểm tích lũy: {user.DiemTichLuy} điểm",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(28, 44),
                AutoSize = true
            };

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 585,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 19, 22, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Size = new Size(102, 38),
                Margin = new Padding(10, 0, 0, 0)
            };
            btnLogout.ApplyHeaderGhostStyle(isDanger: true);
            btnLogout.Click += (s, e) => Close();

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(96, 38),
                Margin = new Padding(10, 0, 0, 0)
            };
            btnRefresh.ApplyHeaderGhostStyle();
            btnRefresh.Click += async (s, e) => await LoadTablesAsync();

            btnNotif = new NotificationBellButton("Thông báo")
            {
                Size = new Size(136, 38),
                Margin = new Padding(10, 0, 0, 0),
                UnreadCount = NotificationService.UnreadCount
            };
            btnNotif.Click += (s, e) => ToggleNotificationDrawer();

            btnTakeaway = new RoundedButton
            {
                Text = "Mua mang về",
                IconKind = CafeTheme.CafeIconKind.Bag,
                Size = new Size(162, 38),
                Margin = new Padding(0),
                NormalColor = CafeTheme.CaramelAccent,
                HoverColor = Color.FromArgb(222, 155, 102),
                ForeColor = CafeTheme.EspressoDark,
                Font = CafeTheme.FontBodyBold(9.4f)
            };
            btnTakeaway.Click += (s, e) => EnterTakeaway(startOnTrackingTab: false);

            hdrRight.Controls.AddRange(new Control[] { btnLogout, btnRefresh, btnNotif, btnTakeaway });
            header.Controls.AddRange(new Control[] { lblTitle, lblUser, hdrRight });

            // Legend bar (Chú thích trạng thái bàn)
            var legendBar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.White };
            legendBar.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, legendBar.Height - 1, legendBar.Width, legendBar.Height - 1);
            };

            var flpLegend = new FlowLayoutPanel
            {
                Location = new Point(22, 10),
                Size = new Size(640, 34),
                BackColor = Color.Transparent,
                WrapContents = false
            };
            flpLegend.Controls.Add(CreateLegendDot("Bàn trống (Nhấn để chọn)", CafeTheme.SuccessGreen));
            flpLegend.Controls.Add(CreateLegendDot("Bàn của bạn (Quay lại)", CafeTheme.InfoBlue));
            flpLegend.Controls.Add(CreateLegendDot("Đang phục vụ", CafeTheme.DangerRed));
            flpLegend.Controls.Add(CreateLegendDot("Chờ thanh toán", CafeTheme.WarningAmber));
            legendBar.Controls.Add(flpLegend);

            lblStatusCount = new Label
            {
                Text = "Đang tải sơ đồ bàn...",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Dock = DockStyle.Right,
                Width = 310,
                Padding = new Padding(0, 0, 24, 0)
            };
            legendBar.Controls.Add(lblStatusCount);

            // Lưới sơ đồ bàn
            flpTables = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(26, 22, 26, 22),
                BackColor = CafeTheme.CreamBg
            };

            pnlNotifDrawer = new NotificationListDrawer(anchorToggle: btnNotif);
            pnlNotifDrawer.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            Controls.Add(flpTables);
            Controls.Add(legendBar);
            Controls.Add(header);
            Controls.Add(pnlNotifDrawer);
            pnlNotifDrawer.BringToFront();

            Resize += (s, e) => PositionNotifDrawer();
            PositionNotifDrawer();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private Panel CreateLegendDot(string text, Color dotColor)
        {
            var p = new Panel { AutoSize = true, Height = 28, Margin = new Padding(0, 0, 22, 0), BackColor = Color.Transparent };
            var dot = new Panel { Location = new Point(0, 7), Size = new Size(14, 14), BackColor = Color.Transparent };
            dot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var br = new SolidBrush(dotColor);
                e.Graphics.FillEllipse(br, 1, 1, 11, 11);
            };
            var lbl = new Label { Text = text, Font = CafeTheme.FontSmall(9.2f), ForeColor = CafeTheme.TextPrimary, Location = new Point(20, 4), AutoSize = true };
            p.Controls.AddRange(new Control[] { dot, lbl });
            return p;
        }

        private void PositionNotifDrawer()
        {
            if (pnlNotifDrawer == null || IsDisposed) return;
            int w = Math.Min(420, Math.Max(320, ClientSize.Width - 40));
            int h = Math.Min(460, Math.Max(260, ClientSize.Height - 110));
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

        private async Task LoadTablesAsync()
        {
            var tablesTask = ApiService.GetAsync<List<TableDto>>("api/tables");
            var takeawayTask = ApiService.GetAsync<List<OrderDto>>("api/orders/my-takeaway");
            await Task.WhenAll(tablesTask, takeawayTask);
            if (IsDisposed || !IsHandleCreated) return;

            var res = tablesTask.Result;
            if (!res.Success || res.Data == null)
            {
                NotificationService.Push("Lỗi tải sơ đồ bàn", res.Message, NotificationKind.Warning);
                return;
            }

            if (takeawayTask.Result.Success && takeawayTask.Result.Data != null)
            {
                int activeTakeaway = takeawayTask.Result.Data.Count(o =>
                    o.TrangThaiDon != OrderStatus.DaHuy &&
                    (o.TrangThaiDon != OrderStatus.DaThanhToan || !o.DaPhaCheXong));
                btnTakeaway.Text = activeTakeaway > 0
                    ? $"Mang về ({activeTakeaway} đơn)"
                    : "Mua mang về";
            }

            _tables = res.Data;
            RenderTables();
        }

        private void HandleTableChanged(TableStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(() =>
            {
                var found = _tables.FirstOrDefault(t => t.MaBan == evt.MaBan);
                if (found != null)
                {
                    found.TrangThai = evt.TrangThai;
                    if (evt.TrangThai == TableStatus.Trong)
                        found.ActiveCustomerId = null;
                    RenderTables();
                }
            });
        }

        private void RenderTables()
        {
            flpTables.SuspendLayout();
            CafeTheme.DisposeChildren(flpTables);

            int trong = _tables.Count(t => t.TrangThai == TableStatus.Trong);
            lblStatusCount.Text = $"Tổng {_tables.Count} bàn  •  Còn trống: {trong} bàn";

            foreach (var tb in _tables)
            {
                flpTables.Controls.Add(CreateTableCard(tb));
            }
            flpTables.ResumeLayout();
        }

        private Panel CreateTableCard(TableDto tb)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            int currentUserId = AppSession.CurrentUser?.UserId ?? -1;
            bool isFree = tb.TrangThai == TableStatus.Trong;
            bool isOwnTable = !isFree && tb.ActiveCustomerId == currentUserId;
            bool canClick = isFree || isOwnTable;

            Color accent = isOwnTable
                ? CafeTheme.InfoBlue
                : tb.TrangThai switch
                {
                    TableStatus.Trong => CafeTheme.SuccessGreen,
                    TableStatus.ChoThanhToan => CafeTheme.WarningAmber,
                    _ => CafeTheme.DangerRed
                };
            string statusText = isOwnTable
                ? "BÀN CỦA BẠN"
                : tb.TrangThai switch
                {
                    TableStatus.Trong => "BÀN TRỐNG",
                    TableStatus.ChoThanhToan => "CHỜ THANH TOÁN",
                    _ => "ĐANG PHỤC VỤ"
                };

            int cw = S(188);
            int ch = S(148);
            var card = new RoundedPanel
            {
                Size = new Size(cw, ch),
                Margin = new Padding(S(10)),
                BorderRadius = S(14),
                FillColor = isOwnTable ? Color.FromArgb(240, 247, 255) : Color.White,
                BorderColor = canClick ? accent : CafeTheme.BorderNormal,
                BorderThickness = canClick ? 2f : 1.2f,
                TopAccentColor = accent,
                TopAccentHeight = S(8),
                Cursor = canClick ? Cursors.Hand : Cursors.No
            };

            var lblName = new Label
            {
                Text = tb.TenBan,
                Font = CafeTheme.FontHeading(14f),
                ForeColor = CafeTheme.TextPrimary,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(S(8), S(26)),
                Size = new Size(cw - S(16), S(36)),
                BackColor = Color.Transparent,
                Cursor = card.Cursor
            };

            var statusTone = isOwnTable
                ? CafeTheme.SemanticTone.Info
                : tb.TrangThai switch
                {
                    TableStatus.Trong => CafeTheme.SemanticTone.Success,
                    TableStatus.ChoThanhToan => CafeTheme.SemanticTone.Warning,
                    _ => CafeTheme.SemanticTone.Danger
                };

            var lblBadge = new PillBadge
            {
                Text = statusText,
                Font = TableBadgeFont,
                Location = new Point(S(16), S(72)),
                Size = new Size(cw - S(32), S(30)),
                Cursor = card.Cursor
            };
            lblBadge.ApplyTone(statusTone);

            var lblHint = new Label
            {
                Text = isOwnTable ? "Nhấn để quay lại đơn" : (isFree ? "Nhấn để ngồi bàn này" : "Không khả dụng"),
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = isOwnTable ? CafeTheme.InfoBlue : CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(S(8), S(112)),
                Size = new Size(cw - S(16), S(22)),
                BackColor = Color.Transparent,
                Cursor = card.Cursor
            };

            EventHandler onClick = async (s, e) => await OnTableClickedAsync(tb);
            card.Click += onClick;
            lblName.Click += onClick;
            lblBadge.Click += onClick;
            lblHint.Click += onClick;

            card.Controls.AddRange(new Control[] { lblName, lblBadge, lblHint });
            return card;
        }

        private async Task OnTableClickedAsync(TableDto tb)
        {
            if (_isSelectingTable) return;
            _isSelectingTable = true;
            try
            {
                int currentUserId = AppSession.CurrentUser?.UserId ?? -1;
                bool isOwnTable = tb.TrangThai != TableStatus.Trong && tb.ActiveCustomerId == currentUserId;

                if (tb.TrangThai != TableStatus.Trong && !isOwnTable)
                {
                    NotificationService.Push(
                        "Bàn không trống",
                        $"{tb.TenBan} hiện đang có khách hoặc chờ thanh toán. Vui lòng chọn bàn trống màu xanh!",
                        NotificationKind.Warning);
                    return;
                }

                var res = await ApiService.PostAsync<SelectTableRequest, TableDto>("api/tables/select", new SelectTableRequest
                {
                    MaBan = tb.MaBan,
                    MaKH = currentUserId
                });

                if (IsDisposed || Disposing) return;

                if (!res.Success || res.Data == null)
                {
                    // Xung đột Concurrency (UC05): ghi vào danh sách thông báo & làm mới sơ đồ bàn
                    NotificationService.Push("Không thể chọn bàn", res.Message, NotificationKind.Warning);
                    await LoadTablesAsync();
                    return;
                }

                EnterTable(res.Data, startOnTrackingTab: isOwnTable);
            }
            finally
            {
                _isSelectingTable = false;
            }
        }

        private void EnterTable(TableDto table, bool startOnTrackingTab)
        {
            IsTakeawaySelected = false;
            SelectedTable = table;
            StartOnTrackingTab = startOnTrackingTab;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void EnterTakeaway(bool startOnTrackingTab)
        {
            IsTakeawaySelected = true;
            SelectedTable = null;
            StartOnTrackingTab = startOnTrackingTab;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}