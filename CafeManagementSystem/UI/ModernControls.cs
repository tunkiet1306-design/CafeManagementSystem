using System.Drawing.Drawing2D;

namespace CafeManagementSystem.UI
{
    public class RoundedPanel : Panel
    {
        public int BorderRadius { get; set; } = 14;
        public Color FillColor { get; set; } = Color.White;
        public Color BorderColor { get; set; } = CafeTheme.BorderNormal;
        public float BorderThickness { get; set; } = 1f;
        public Color TopAccentColor { get; set; } = Color.Transparent;
        public int TopAccentHeight { get; set; } = 0;

        public RoundedPanel()
        {
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Math.Max(2, Width - 3), Math.Max(2, Height - 3));
            using var path = CafeTheme.CreateRoundedPath(rect, BorderRadius);
            using var fillBrush = new SolidBrush(FillColor);
            e.Graphics.FillPath(fillBrush, path);

            if (TopAccentHeight > 0 && TopAccentColor != Color.Transparent)
            {
                var prevClip = e.Graphics.Clip;
                e.Graphics.SetClip(path, CombineMode.Intersect);
                using var accentBrush = new SolidBrush(TopAccentColor);
                e.Graphics.FillRectangle(accentBrush, rect.X, rect.Y, rect.Width, TopAccentHeight);
                e.Graphics.Clip = prevClip;
            }

            if (BorderThickness > 0 && BorderColor != Color.Transparent)
            {
                using var pen = new Pen(BorderColor, BorderThickness);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    public class PillBadge : Control
    {
        public Color FillColor { get; set; } = CafeTheme.SuccessGreen;
        public Color BorderColor { get; set; } = Color.Transparent;
        public float BorderThickness { get; set; } = 1f;
        public int BorderRadius { get; set; } = 12;

        public PillBadge()
        {
            SetStyle(
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            ForeColor = Color.White;
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold);
            Size = new Size(110, 26);
        }

        public void ApplyTone(CafeTheme.SemanticTone tone)
        {
            var (back, fore, border) = CafeTheme.GetSemanticColors(tone);
            FillColor = back;
            ForeColor = fore;
            BorderColor = border;
            BorderThickness = 1f;
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Math.Max(2, Width - 3), Math.Max(2, Height - 3));
            using var path = CafeTheme.CreateRoundedPath(rect, Math.Min(BorderRadius, rect.Height / 2));
            using var fill = new SolidBrush(FillColor);
            e.Graphics.FillPath(fill, path);

            if (BorderThickness > 0 && BorderColor != Color.Transparent)
            {
                using var borderPen = new Pen(BorderColor, BorderThickness);
                e.Graphics.DrawPath(borderPen, path);
            }

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                rect,
                ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    public class RoundedButton : Button
    {
        public int BorderRadius { get; set; } = 10;
        public Color NormalColor { get; set; } = CafeTheme.CoffeePrimary;
        public Color HoverColor { get; set; } = CafeTheme.CoffeeHover;
        public Color BorderColor { get; set; } = Color.Transparent;
        public float BorderThickness { get; set; } = 0f;
        public CafeTheme.CafeIconKind? IconKind { get; set; }

        private bool _isHovered;
        private bool _isPressed;

        public RoundedButton()
        {
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            ForeColor = Color.White;
            Font = CafeTheme.FontBodyBold(10.5f);
            BackColor = Color.Transparent;
        }

        public void ApplyHeaderGhostStyle(bool isDanger = false)
        {
            NormalColor = CafeTheme.HeaderGhostBg;
            HoverColor = isDanger ? Color.FromArgb(110, 40, 38) : CafeTheme.HeaderGhostHover;
            BorderColor = isDanger ? Color.FromArgb(220, 115, 115) : CafeTheme.HeaderGhostBorder;
            BorderThickness = 1f;
            ForeColor = isDanger ? Color.FromArgb(254, 215, 215) : Color.White;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _isHovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _isHovered = false; _isPressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { _isPressed = true; Invalidate(); base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { _isPressed = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        private static Color ResolveParentBackground(Control? parent)
        {
            while (parent != null)
            {
                if (parent is RoundedPanel rp && rp.FillColor != Color.Transparent)
                    return rp.FillColor;
                if (parent.BackColor != Color.Transparent)
                    return parent.BackColor;
                parent = parent.Parent;
            }
            return Color.White;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(ResolveParentBackground(Parent));

            var rect = new Rectangle(1, 1, Math.Max(2, Width - 3), Math.Max(2, Height - 3));
            using var path = CafeTheme.CreateRoundedPath(rect, BorderRadius);

            Color bg = !Enabled
                ? Color.FromArgb(190, 182, 176)
                : _isPressed
                    ? ControlPaint.Dark(HoverColor, 0.08f)
                    : _isHovered ? HoverColor : NormalColor;

            using var brush = new SolidBrush(bg);
            e.Graphics.FillPath(brush, path);

            if (BorderThickness > 0 && BorderColor != Color.Transparent)
            {
                using var pen = new Pen(BorderColor, BorderThickness);
                e.Graphics.DrawPath(pen, path);
            }

            if (Focused && ShowFocusCues && Enabled)
            {
                var focusRect = new Rectangle(rect.X + 2, rect.Y + 2, Math.Max(2, rect.Width - 4), Math.Max(2, rect.Height - 4));
                using var focusPath = CafeTheme.CreateRoundedPath(focusRect, Math.Max(2, BorderRadius - 2));
                using var focusPen = new Pen(CafeTheme.CaramelAccent, 1.8f);
                e.Graphics.DrawPath(focusPen, focusPath);
            }

            Color textCol = Enabled ? ForeColor : Color.FromArgb(245, 245, 245);
            if (IconKind.HasValue)
            {
                int maxIcon = CafeTheme.Scale(this, 16);
                int minIcon = CafeTheme.Scale(this, 12);
                int iconSize = Math.Min(maxIcon, Math.Max(minIcon, Height - CafeTheme.Scale(this, 16)));
                int gap = CafeTheme.Scale(this, 6);
                int padH = CafeTheme.Scale(this, 8);
                int textW = TextRenderer.MeasureText(Text, Font, rect.Size, TextFormatFlags.NoPrefix).Width;
                int totalW = iconSize + gap + textW;
                int startX = rect.X + Math.Max(padH, (rect.Width - totalW) / 2);
                var iconRect = new Rectangle(startX, rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize);
                CafeTheme.DrawVectorIcon(e.Graphics, IconKind.Value, iconRect, textCol, 1.7f);

                var textRect = new Rectangle(iconRect.Right + gap, rect.Y, Math.Max(10, rect.Right - (iconRect.Right + gap) - CafeTheme.Scale(this, 6)), rect.Height);
                TextRenderer.DrawText(
                    e.Graphics,
                    Text,
                    Font,
                    textRect,
                    textCol,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    Text,
                    Font,
                    rect,
                    textCol,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    public class ModernTextBox : UserControl
    {
        private readonly TextBox _inner;
        private readonly Label _btnToggle;
        private bool _isFocused;
        private bool _isPassword;

        public int BorderRadius { get; set; } = 10;
        public Color FillColor { get; set; } = CafeTheme.SoftInputBg;
        public Color FocusBorderColor { get; set; } = CafeTheme.CaramelAccent;
        public Color NormalBorderColor { get; set; } = CafeTheme.BorderNormal;
        public event EventHandler? ValueChanged;

        public string Value
        {
            get => _inner.Text;
            set => _inner.Text = value;
        }

        public string Placeholder
        {
            get => _inner.PlaceholderText;
            set => _inner.PlaceholderText = value;
        }

        public bool IsPassword
        {
            get => _isPassword;
            set
            {
                _isPassword = value;
                _inner.UseSystemPasswordChar = value;
                _btnToggle.Visible = value;
                _btnToggle.Text = "Hiện";
                LayoutInner();
            }
        }

        public ModernTextBox()
        {
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            Size = new Size(340, 44);
            BackColor = Color.Transparent;
            Cursor = Cursors.IBeam;

            _inner = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = CafeTheme.FontBody(10.5f),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = FillColor
            };
            _inner.GotFocus += (s, e) => { _isFocused = true; _inner.BackColor = Color.White; Invalidate(); };
            _inner.LostFocus += (s, e) => { _isFocused = false; _inner.BackColor = Enabled ? FillColor : Color.FromArgb(240, 236, 232); Invalidate(); };
            _inner.TextChanged += (s, e) => ValueChanged?.Invoke(this, EventArgs.Empty);
            EnabledChanged += (s, e) =>
            {
                _inner.Enabled = Enabled;
                _inner.BackColor = Enabled ? (_isFocused ? Color.White : FillColor) : Color.FromArgb(240, 236, 232);
                Invalidate();
            };
            _btnToggle = new Label
            {
                Text = "Hiện",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                BackColor = Color.Transparent,
                AutoSize = true,
                Cursor = Cursors.Hand,
                Visible = false
            };
            _btnToggle.Click += (s, e) =>
            {
                _inner.UseSystemPasswordChar = !_inner.UseSystemPasswordChar;
                _btnToggle.Text = _inner.UseSystemPasswordChar ? "Hiện" : "Ẩn";
                _inner.Focus();
            };

            Controls.Add(_inner);
            Controls.Add(_btnToggle);
            Click += (s, e) => _inner.Focus();
            LayoutInner();
        }

        public void ClearValue() => _inner.Clear();

        private void LayoutInner()
        {
            if (_inner == null || _btnToggle == null) return;

            int padX = 14;
            int rightReserve = _btnToggle.Visible ? _btnToggle.Width + 18 : padX;
            _inner.Location = new Point(padX, Math.Max(4, (Height - _inner.Height) / 2));
            _inner.Width = Math.Max(40, Width - padX - rightReserve);

            if (_btnToggle.Visible)
            {
                _btnToggle.Location = new Point(Width - _btnToggle.Width - 12, (Height - _btnToggle.Height) / 2);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutInner();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Math.Max(2, Width - 3), Math.Max(2, Height - 3));
            using var path = CafeTheme.CreateRoundedPath(rect, BorderRadius);

            Color effectiveFill = !Enabled ? Color.FromArgb(240, 236, 232) : (_isFocused ? Color.White : FillColor);
            using var bgBrush = new SolidBrush(effectiveFill);
            e.Graphics.FillPath(bgBrush, path);

            using var pen = new Pen(_isFocused ? FocusBorderColor : NormalBorderColor, _isFocused ? 1.8f : 1.1f);
            e.Graphics.DrawPath(pen, path);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            LayoutInner();
        }
    }

    // Control nhập mã OTP 6 chữ số riêng biệt, tự động nhảy ô và hỗ trợ dán (Ctrl+V)
    public class OtpInputControl : UserControl
    {
        private readonly TextBox[] _boxes = new TextBox[6];
        private int _focusedIndex = -1;
        private bool _updating;

        public string Code => string.Concat(_boxes.Select(b => b.Text.Trim()));

        public OtpInputControl()
        {
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            Size = new Size(340, 52);
            BackColor = Color.Transparent;

            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                var tb = new TextBox
                {
                    BorderStyle = BorderStyle.None,
                    TextAlign = HorizontalAlignment.Center,
                    Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                    ForeColor = CafeTheme.EspressoDark,
                    BackColor = CafeTheme.SoftInputBg,
                    MaxLength = 6 // cho phép dán 6 số cùng lúc
                };

                tb.GotFocus += (s, e) => { _focusedIndex = idx; tb.BackColor = Color.White; tb.SelectAll(); Invalidate(); };
                tb.LostFocus += (s, e) => { if (_focusedIndex == idx) _focusedIndex = -1; tb.BackColor = CafeTheme.SoftInputBg; Invalidate(); };

                tb.KeyPress += (s, e) =>
                {
                    if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                        e.Handled = true;
                };

                tb.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Back && string.IsNullOrEmpty(tb.Text) && idx > 0)
                    {
                        _boxes[idx - 1].Clear();
                        _boxes[idx - 1].Focus();
                        e.SuppressKeyPress = true;
                    }
                    else if (e.KeyCode == Keys.Left && idx > 0)
                    {
                        _boxes[idx - 1].Focus();
                        e.SuppressKeyPress = true;
                    }
                    else if (e.KeyCode == Keys.Right && idx < 5)
                    {
                        _boxes[idx + 1].Focus();
                        e.SuppressKeyPress = true;
                    }
                };

                tb.TextChanged += (s, e) =>
                {
                    if (_updating) return;
                    _updating = true;
                    try
                    {
                        string digits = new string(tb.Text.Where(char.IsDigit).ToArray());
                        if (digits.Length > 1)
                        {
                            // Người dùng dán nhiều số
                            for (int k = 0; k < 6 && k < digits.Length; k++)
                                _boxes[k].Text = digits[k].ToString();
                            _boxes[Math.Min(digits.Length, 5)].Focus();
                        }
                        else
                        {
                            tb.Text = digits;
                            if (digits.Length == 1 && idx < 5)
                                _boxes[idx + 1].Focus();
                        }
                    }
                    finally { _updating = false; }
                };

                _boxes[i] = tb;
                Controls.Add(tb);
            }

            LayoutBoxes();
        }

        public void Clear()
        {
            _updating = true;
            foreach (var b in _boxes) b.Clear();
            _updating = false;
            _boxes[0].Focus();
        }

        private Rectangle GetBoxRect(int index)
        {
            int gap = 10;
            int boxW = (Width - gap * 5 - 4) / 6;
            int boxH = Height - 4;
            int x = 2 + index * (boxW + gap);
            return new Rectangle(x, 2, boxW, boxH);
        }


        private void LayoutBoxes()
        {
            for (int i = 0; i < 6; i++)
            {
                if (_boxes[i] == null) continue;
                var r = GetBoxRect(i);
                _boxes[i].Width = Math.Max(14, r.Width - 14);
                _boxes[i].Location = new Point(r.X + 7, r.Y + Math.Max(6, (r.Height - _boxes[i].Height) / 2));
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBoxes();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 40 || Height < 12) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < 6; i++)
            {
                var r = GetBoxRect(i);
                bool focused = i == _focusedIndex;
                using var path = CafeTheme.CreateRoundedPath(r, 10);
                using var bg = new SolidBrush(focused ? Color.White : CafeTheme.SoftInputBg);
                e.Graphics.FillPath(bg, path);

                using var pen = new Pen(focused ? CafeTheme.CaramelAccent : CafeTheme.BorderNormal, focused ? 2f : 1.2f);
                e.Graphics.DrawPath(pen, path);
            }
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            LayoutBoxes();
        }
    }
}