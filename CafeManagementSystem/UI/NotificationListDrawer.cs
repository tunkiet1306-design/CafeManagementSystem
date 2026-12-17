using CafeManagementSystem.Services;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.UI
{
    /// <summary>
    /// Nút chuông thông báo kèm badge số lượng chưa đọc, dùng chung cho tất cả các màn hình (Quản lý, Thu ngân, KDS, Khách hàng).
    /// </summary>
    public sealed class NotificationBellButton : Control
    {
        private static readonly Font BadgeFont = new("Segoe UI", 8f, FontStyle.Bold);
        private bool _isHovered;
        private int _unreadCount;

        public Color NormalColor { get; set; } = Color.FromArgb(64, 43, 33);
        public Color HoverColor { get; set; } = CafeTheme.CoffeePrimary;
        public Color BorderColor { get; set; } = CafeTheme.CaramelAccent;
        public int BorderRadius { get; set; } = 10;

        public int UnreadCount
        {
            get => _unreadCount;
            set
            {
                if (_unreadCount == value) return;
                _unreadCount = Math.Max(0, value);
                Invalidate();
            }
        }

        public NotificationBellButton(string label = "Thông báo")
        {
            SetStyle(
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Selectable |
                ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Text = label.Replace("🔔", string.Empty).Trim();
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            ForeColor = Color.White;
            Font = CafeTheme.FontBodyBold(9.2f);
            Size = new Size(138, 38);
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

            var rect = new Rectangle(1, 1, Math.Max(2, Width - 3), Math.Max(2, Height - 3));
            using var path = CafeTheme.CreateRoundedPath(rect, BorderRadius);

            Color fillCol = _isHovered
                ? HoverColor
                : (_unreadCount > 0 ? Color.FromArgb(95, 58, 40) : NormalColor);
            using var fill = new SolidBrush(fillCol);
            g.FillPath(fill, path);

            Color borderCol = _unreadCount > 0 ? CafeTheme.CaramelAccent : BorderColor;
            if (borderCol != Color.Transparent)
            {
                using var pen = new Pen(borderCol, _unreadCount > 0 ? 1.4f : 1f);
                g.DrawPath(pen, path);
            }

            if (Focused && ShowFocusCues)
            {
                var focusRect = new Rectangle(rect.X + 2, rect.Y + 2, Math.Max(2, rect.Width - 4), Math.Max(2, rect.Height - 4));
                using var fPath = CafeTheme.CreateRoundedPath(focusRect, Math.Max(2, BorderRadius - 2));
                using var fPen = new Pen(CafeTheme.CaramelAccent, 1.8f);
                g.DrawPath(fPen, fPath);
            }

            int iconSize = CafeTheme.Scale(this, 15);
            int leftPad = CafeTheme.Scale(this, 11);
            int iconGap = CafeTheme.Scale(this, 6);
            var iconRect = new Rectangle(leftPad, (Height - iconSize) / 2, iconSize, iconSize);
            CafeTheme.DrawVectorIcon(g, CafeTheme.CafeIconKind.Bell, iconRect, ForeColor, 1.7f);

            int badgeW = _unreadCount > 0
                ? Math.Max(CafeTheme.Scale(this, 26), TextRenderer.MeasureText(_unreadCount > 99 ? "99+" : _unreadCount.ToString(), BadgeFont, Size, TextFormatFlags.NoPrefix).Width + CafeTheme.Scale(this, 10))
                : 0;
            int badgeH = CafeTheme.Scale(this, 22);
            int rightMargin = CafeTheme.Scale(this, 8);
            int rightPad = _unreadCount > 0 ? badgeW + rightMargin + CafeTheme.Scale(this, 4) : CafeTheme.Scale(this, 10);
            var textRect = new Rectangle(iconRect.Right + iconGap, 0, Math.Max(20, Width - iconRect.Right - iconGap - rightPad), Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                ForeColor,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix);

            if (_unreadCount > 0)
            {
                string badgeText = _unreadCount > 99 ? "99+" : _unreadCount.ToString();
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

    /// <summary>
    /// Bảng danh sách thông báo dạng ngăn kéo thả xuống (không chặn thao tác như MessageBox popup).
    /// </summary>
    public sealed class NotificationListDrawer : RoundedPanel
    {
        private static readonly Font TitleFont = CafeTheme.FontBodyBold(9.2f);
        private static readonly Font MsgFont = CafeTheme.FontSmall(8.6f);
        private static readonly Font TimeFont = CafeTheme.FontSmall(8f);
        private static readonly Font EmptyFont = CafeTheme.FontBody(9.4f);
        private static readonly Font CloseFont = new("Segoe UI", 11f, FontStyle.Bold);

        private readonly Label _lblHeaderCount;
        private readonly FlowLayoutPanel _flpList;
        private readonly Action<string?>? _onNavigate;
        private readonly DrawerDismissFilter _dismissFilter;
        private Control? _anchorToggle;
        private bool _filterAttached;

        public NotificationListDrawer(Action<string?>? onNavigate = null, Control? anchorToggle = null)
        {
            _onNavigate = onNavigate;
            _anchorToggle = anchorToggle;
            _dismissFilter = new DrawerDismissFilter(this);

            BorderRadius = 14;
            FillColor = Color.White;
            BorderColor = CafeTheme.CaramelAccent;
            BorderThickness = 1.6f;
            Visible = false;
            Padding = new Padding(0);
            Size = new Size(410, 460);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = CafeTheme.EspressoDark,
                Padding = new Padding(14, 0, 10, 0)
            };

            var lblTitle = new Label
            {
                Text = "DANH SÁCH THÔNG BÁO",
                Font = CafeTheme.FontSubHeading(10.2f),
                ForeColor = Color.White,
                Location = new Point(14, 15),
                AutoSize = true
            };

            _lblHeaderCount = new Label
            {
                Text = "(0 mục)",
                Font = CafeTheme.FontSmall(8.4f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(196, 17),
                AutoSize = false,
                AutoEllipsis = true,
                Height = 20
            };

            var btnClose = new Label
            {
                Text = "✕",
                Dock = DockStyle.Right,
                Width = 34,
                Font = CloseFont,
                ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand
            };
            btnClose.Click += (s, e) => Visible = false;

            void LayoutHeaderCount()
            {
                int left = lblTitle.Right + CafeTheme.Scale(this, 8);
                int maxW = Math.Max(40, btnClose.Left - left - CafeTheme.Scale(this, 6));
                _lblHeaderCount.Location = new Point(left, lblTitle.Top + CafeTheme.Scale(this, 2));
                _lblHeaderCount.Width = maxW;
            }
            header.Layout += (s, e) => LayoutHeaderCount();
            lblTitle.SizeChanged += (s, e) => LayoutHeaderCount();

            header.Controls.AddRange(new Control[] { lblTitle, _lblHeaderCount, btnClose });
            LayoutHeaderCount();

            var toolbar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = CafeTheme.CreamBg,
                Padding = new Padding(14, 6, 14, 6)
            };
            toolbar.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, toolbar.Height - 1, toolbar.Width, toolbar.Height - 1);
            };

            var lnkReadAll = new LinkLabel
            {
                Text = "Đánh dấu đã đọc hết",
                Font = CafeTheme.FontSmall(8.6f),
                LinkColor = CafeTheme.InfoBlue,
                ActiveLinkColor = CafeTheme.CoffeePrimary,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Location = new Point(14, 8),
                AutoSize = true
            };
            lnkReadAll.Click += (s, e) => NotificationService.MarkAllRead();

            var lnkClear = new LinkLabel
            {
                Text = "Xóa danh sách",
                Font = CafeTheme.FontSmall(8.6f),
                LinkColor = CafeTheme.DangerRed,
                ActiveLinkColor = CafeTheme.EspressoDark,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Dock = DockStyle.Right,
                TextAlign = ContentAlignment.MiddleRight,
                AutoSize = true
            };
            lnkClear.Click += (s, e) => NotificationService.Clear(syncServer: true);

            toolbar.Controls.AddRange(new Control[] { lnkReadAll, lnkClear });

            _flpList = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.White,
                Padding = new Padding(10, 10, 10, 10)
            };

            Controls.Add(_flpList);
            Controls.Add(toolbar);
            Controls.Add(header);

            SizeChanged += (s, e) =>
            {
                if (Visible) RenderItems();
            };
        }

        public void SetToggleAnchor(Control? anchor) => _anchorToggle = anchor;

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && !IsDisposed)
            {
                if (!_filterAttached)
                {
                    Application.AddMessageFilter(_dismissFilter);
                    _filterAttached = true;
                }
            }
            else if (_filterAttached)
            {
                Application.RemoveMessageFilter(_dismissFilter);
                _filterAttached = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (_filterAttached)
            {
                Application.RemoveMessageFilter(_dismissFilter);
                _filterAttached = false;
            }
            base.Dispose(disposing);
        }

        private sealed class DrawerDismissFilter : IMessageFilter
        {
            private const int WM_KEYDOWN = 0x0100;
            private const int WM_LBUTTONDOWN = 0x0201;
            private const int WM_RBUTTONDOWN = 0x0204;
            private const int WM_NCLBUTTONDOWN = 0x00A1;
            private const int WM_NCRBUTTONDOWN = 0x00A4;

            private readonly NotificationListDrawer _drawer;
            public DrawerDismissFilter(NotificationListDrawer drawer) => _drawer = drawer;

            public bool PreFilterMessage(ref Message m)
            {
                if (!_drawer.Visible || _drawer.IsDisposed || !_drawer.IsHandleCreated)
                    return false;

                var owner = _drawer.FindForm();
                if (owner == null || owner.IsDisposed || Form.ActiveForm != owner)
                    return false;

                if (m.Msg == WM_KEYDOWN && (Keys)(m.WParam.ToInt32() & 0xFFFF) == Keys.Escape)
                {
                    _drawer.Visible = false;
                    return true;
                }

                if (m.Msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_NCLBUTTONDOWN or WM_NCRBUTTONDOWN)
                {
                    Point screenPos = Control.MousePosition;
                    bool inDrawer = _drawer.ClientRectangle.Contains(_drawer.PointToClient(screenPos));
                    bool inAnchor = _drawer._anchorToggle is { IsDisposed: false, IsHandleCreated: true } anchor
                        && anchor.ClientRectangle.Contains(anchor.PointToClient(screenPos));

                    if (!inDrawer && !inAnchor)
                        _drawer.Visible = false;
                }

                return false;
            }
        }

        public void Toggle(bool markReadOnOpen = false)
        {
            Visible = !Visible;
            if (Visible)
            {
                BringToFront();
                RenderItems();
                if (markReadOnOpen)
                    NotificationService.MarkAllRead();
            }
        }

        public void RenderItems()
        {
            if (IsDisposed) return;

            var items = NotificationService.GetAll();
            int unread = items.Count(x => !x.IsRead);
            _lblHeaderCount.Text = unread > 0 ? $"({unread} chưa đọc)" : $"({items.Count} mục)";

            int S(int px) => CafeTheme.Scale(this, px);
            int cardW = Math.Max(S(240), _flpList.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(22));

            _flpList.SuspendLayout();
            while (_flpList.Controls.Count > 0)
            {
                var old = _flpList.Controls[0];
                _flpList.Controls.RemoveAt(0);
                old.Dispose();
            }

            if (items.Count == 0)
            {
                _flpList.Controls.Add(new Label
                {
                    Text = "Chưa có thông báo nào trong phiên làm việc này.",
                    Font = EmptyFont,
                    ForeColor = CafeTheme.TextSecondary,
                    Size = new Size(cardW, S(64)),
                    TextAlign = ContentAlignment.MiddleCenter
                });
            }
            else
            {
                foreach (var it in items)
                {
                    Color accent = it.Kind switch
                    {
                        NotificationKind.Success => CafeTheme.SuccessGreen,
                        NotificationKind.Warning => CafeTheme.WarningAmber,
                        NotificationKind.Urgent => CafeTheme.DangerRed,
                        _ => CafeTheme.InfoBlue
                    };

                    int textLeft = S(16);
                    int textW = Math.Max(S(160), cardW - textLeft - S(14));
                    int msgH = Math.Max(
                        S(20),
                        TextRenderer.MeasureText(it.Message, MsgFont, new Size(textW, 0), TextFormatFlags.WordBreak).Height + S(4));

                    int cardH = S(42) + msgH;
                    var card = new RoundedPanel
                    {
                        Size = new Size(cardW, cardH),
                        Margin = new Padding(0, 0, 0, S(8)),
                        BorderRadius = S(10),
                        FillColor = it.IsRead ? Color.White : Color.FromArgb(255, 249, 241),
                        BorderColor = it.IsRead ? CafeTheme.BorderNormal : accent,
                        BorderThickness = it.IsRead ? 1f : 1.4f,
                        Cursor = Cursors.Hand
                    };

                    var bar = new Panel
                    {
                        Location = new Point(S(5), S(8)),
                        Size = new Size(S(4), cardH - S(16)),
                        BackColor = accent,
                        Cursor = Cursors.Hand
                    };

                    var lblTitle = new Label
                    {
                        Text = (it.IsRead ? "" : "● ") + it.Title,
                        UseMnemonic = false,
                        Font = TitleFont,
                        ForeColor = it.IsRead ? CafeTheme.EspressoDark : accent,
                        Location = new Point(textLeft, S(8)),
                        Size = new Size(textW - S(62), S(20)),
                        AutoEllipsis = true,
                        BackColor = Color.Transparent,
                        Cursor = Cursors.Hand
                    };

                    var lblTime = new Label
                    {
                        Text = it.Timestamp.ToString("HH:mm:ss"),
                        Font = TimeFont,
                        ForeColor = CafeTheme.TextSecondary,
                        TextAlign = ContentAlignment.MiddleRight,
                        Location = new Point(cardW - S(72), S(8)),
                        Size = new Size(S(60), S(20)),
                        BackColor = Color.Transparent,
                        Cursor = Cursors.Hand
                    };

                    var lblMsg = new Label
                    {
                        Text = it.Message,
                        UseMnemonic = false,
                        Font = MsgFont,
                        ForeColor = CafeTheme.TextPrimary,
                        Location = new Point(textLeft, S(30)),
                        Size = new Size(textW, msgH),
                        BackColor = Color.Transparent,
                        Cursor = Cursors.Hand
                    };

                    EventHandler clickHandler = (s, e) =>
                    {
                        NotificationService.MarkRead(it.Id);
                        if (!string.IsNullOrEmpty(it.TargetTab))
                        {
                            Visible = false;
                            _onNavigate?.Invoke(it.TargetTab);
                        }
                    };

                    card.Click += clickHandler;
                    bar.Click += clickHandler;
                    lblTitle.Click += clickHandler;
                    lblTime.Click += clickHandler;
                    lblMsg.Click += clickHandler;

                    card.Controls.AddRange(new Control[] { bar, lblTitle, lblTime, lblMsg });
                    _flpList.Controls.Add(card);
                }
            }

            _flpList.ResumeLayout();
        }
    }
}
