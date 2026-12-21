using CafeManagementSystem.UI;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CafeManagementSystem.Forms.Admin
{
    internal static class AdminUiHelper
    {
        public static Panel CreatePageHeader(string title, string subtitle)
        {
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Color.White,
                Padding = new Padding(22, 10, 22, 10)
            };
            header.Paint += (s, e) =>
            {
                using var pen = new Pen(CafeTheme.BorderNormal, 1f);
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            var lblTitle = new Label
            {
                Text = title,
                UseMnemonic = false,
                Font = CafeTheme.FontHeading(14f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(22, 10),
                AutoSize = true
            };

            var lblSub = new Label
            {
                Text = subtitle,
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(22, 38),
                AutoSize = true
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);
            return header;
        }

        public static DataGridView CreateFlatGrid()
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                GridColor = CafeTheme.BorderNormal,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                RowHeadersVisible = false,
                EnableHeadersVisualStyles = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 40
            };

            grid.RowTemplate.Height = 36;

            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = CafeTheme.EspressoDark,
                ForeColor = Color.White,
                Font = CafeTheme.FontBodyBold(9.5f),
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                SelectionBackColor = CafeTheme.EspressoDark,
                SelectionForeColor = Color.White
            };

            grid.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.White,
                ForeColor = CafeTheme.TextPrimary,
                Font = CafeTheme.FontBody(9.5f),
                SelectionBackColor = Color.FromArgb(245, 232, 220),
                SelectionForeColor = CafeTheme.EspressoDark,
                Padding = new Padding(8, 4, 8, 4)
            };

            grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = CafeTheme.CreamBg,
                ForeColor = CafeTheme.TextPrimary,
                SelectionBackColor = Color.FromArgb(245, 232, 220),
                SelectionForeColor = CafeTheme.EspressoDark,
                Padding = new Padding(8, 4, 8, 4)
            };

            return grid;
        }

        public static Label CreateFieldLabel(string text, int x, int y) => new()
        {
            Text = text,
            Font = CafeTheme.FontBodyBold(9f),
            ForeColor = CafeTheme.TextPrimary,
            Location = new Point(x, y),
            AutoSize = true
        };

        public static ComboBox CreateStyledComboBox(int x, int y, int width) => new()
        {
            Location = new Point(x, y),
            Width = width,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = CafeTheme.FontBody(10f),
            BackColor = CafeTheme.SoftInputBg,
            ForeColor = CafeTheme.TextPrimary,
            FlatStyle = FlatStyle.Flat
        };

        public static RoundedButton CreateTabButton(string text, bool active) => new()
        {
            Text = text,
            Size = new Size(210, 36),
            BorderRadius = 9,
            Font = CafeTheme.FontBodyBold(9.5f),
            NormalColor = active ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg,
            HoverColor = active ? CafeTheme.CoffeeHover : Color.FromArgb(236, 228, 218),
            ForeColor = active ? Color.White : CafeTheme.TextPrimary,
            BorderColor = active ? CafeTheme.CoffeePrimary : CafeTheme.BorderNormal,
            BorderThickness = 1f
        };

        public static void SetTabButtonState(RoundedButton btn, bool active)
        {
            btn.NormalColor = active ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg;
            btn.HoverColor = active ? CafeTheme.CoffeeHover : Color.FromArgb(236, 228, 218);
            btn.ForeColor = active ? Color.White : CafeTheme.TextPrimary;
            btn.BorderColor = active ? CafeTheme.CoffeePrimary : CafeTheme.BorderNormal;
            btn.Invalidate();
        }

        /// <summary>
        /// Gắn debounce cho ô tìm kiếm ModernTextBox để tránh bắn API liên tục trên từng phím gõ.
        /// Timer tự động dọn dẹp khi Control chủ quản bị Dispose.
        /// </summary>
        public static System.Windows.Forms.Timer AttachSearchDebounce(
            Control owner,
            ModernTextBox textBox,
            Func<Task> onDebounced,
            int delayMs = 300)
        {
            var timer = new System.Windows.Forms.Timer { Interval = Math.Max(50, delayMs) };
            timer.Tick += async (s, e) =>
            {
                timer.Stop();
                if (owner.IsDisposed || !owner.IsHandleCreated) return;
                await onDebounced();
            };

            textBox.ValueChanged += (s, e) =>
            {
                if (owner.IsDisposed) return;
                timer.Stop();
                timer.Start();
            };

            owner.Disposed += (s, e) =>
            {
                timer.Stop();
                timer.Dispose();
            };

            return timer;
        }

        private static readonly Regex ThousandCommaNumberRegex = new(@"^[1-9]\d{0,2}(,\d{3})+(\.\d+)?$", RegexOptions.Compiled);

        public static bool ParseQuantity(string? raw, out decimal value)
        {
            string trimmed = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                value = 0m;
                return false;
            }

            string normalized = ThousandCommaNumberRegex.IsMatch(trimmed)
                ? trimmed.Replace(",", string.Empty)
                : trimmed.Replace(',', '.');

            return decimal.TryParse(
                normalized,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out value);
        }
    }
}

