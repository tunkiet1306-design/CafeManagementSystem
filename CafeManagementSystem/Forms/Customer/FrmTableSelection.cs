using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmTableSelection : Form
    {
        private FlowLayoutPanel flpTables = null!;
        private Label lblStatusCount = null!;
        private List<TableDto> _tables = new();

        public FrmTableSelection()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadTablesAsync();
            SignalRService.OnTableStatusChanged += HandleTableChanged;
            FormClosed += (s, e) => SignalRService.OnTableStatusChanged -= HandleTableChanged;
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

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(105, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(730, 19)
            };
            btnRefresh.Click += async (s, e) => await LoadTablesAsync();

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Size = new Size(105, 38),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(848, 19)
            };
            btnLogout.Click += (s, e) => Close();

            header.Controls.AddRange(new Control[] { lblTitle, lblUser, btnRefresh, btnLogout });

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
            flpLegend.Controls.Add(CreateLegendDot("Đang phục vụ", CafeTheme.DangerRed));
            flpLegend.Controls.Add(CreateLegendDot("Chờ thanh toán", CafeTheme.WarningAmber));
            legendBar.Controls.Add(flpLegend);

            lblStatusCount = new Label
            {
                Text = "Đang tải sơ đồ bàn...",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(620, 14),
                Size = new Size(330, 24)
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

            Controls.Add(flpTables);
            Controls.Add(legendBar);
            Controls.Add(header);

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

        private async Task LoadTablesAsync()
        {
            var res = await ApiService.GetAsync<List<TableDto>>("api/tables");
            if (!res.Success || res.Data == null)
            {
                MessageBox.Show(res.Message, "Lỗi tải sơ đồ bàn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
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
                    RenderTables();
                }
            });
        }

        private void RenderTables()
        {
            flpTables.SuspendLayout();
            flpTables.Controls.Clear();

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
            bool isFree = tb.TrangThai == TableStatus.Trong;
            Color accent = tb.TrangThai switch
            {
                TableStatus.Trong => CafeTheme.SuccessGreen,
                TableStatus.ChoThanhToan => CafeTheme.WarningAmber,
                _ => CafeTheme.DangerRed
            };
            string statusText = tb.TrangThai switch
            {
                TableStatus.Trong => "BÀN TRỐNG",
                TableStatus.ChoThanhToan => "CHỜ THANH TOÁN",
                _ => "ĐANG PHỤC VỤ"
            };

            var card = new RoundedPanel
            {
                Size = new Size(184, 142),
                Margin = new Padding(10),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = isFree ? accent : CafeTheme.BorderNormal,
                BorderThickness = isFree ? 2f : 1.2f,
                Cursor = isFree ? Cursors.Hand : Cursors.No
            };

            // Dải màu trên cùng của thẻ bàn
            var strip = new Panel { Location = new Point(12, 12), Size = new Size(160, 6), BackColor = accent };

            var lblName = new Label
            {
                Text = tb.TenBan,
                Font = CafeTheme.FontHeading(14f),
                ForeColor = CafeTheme.TextPrimary,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(8, 30),
                Size = new Size(168, 34),
                BackColor = Color.Transparent,
                Cursor = card.Cursor
            };

            var lblBadge = new Label
            {
                Text = statusText,
                Font = new Font("Segoe UI Semibold", 8.2f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = accent,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(12, 74),
                Size = new Size(160, 28),
                Cursor = card.Cursor
            };

            var lblHint = new Label
            {
                Text = isFree ? "Nhấn để ngồi bàn này" : "Không khả dụng",
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(8, 110),
                Size = new Size(168, 20),
                BackColor = Color.Transparent,
                Cursor = card.Cursor
            };

            EventHandler onClick = async (s, e) => await OnTableClickedAsync(tb);
            card.Click += onClick;
            lblName.Click += onClick;
            lblBadge.Click += onClick;
            lblHint.Click += onClick;

            card.Controls.AddRange(new Control[] { strip, lblName, lblBadge, lblHint });
            return card;
        }

        private async Task OnTableClickedAsync(TableDto tb)
        {
            if (tb.TrangThai != TableStatus.Trong)
            {
                MessageBox.Show($"{tb.TenBan} hiện đang có khách hoặc chờ thanh toán. Vui lòng chọn bàn màu xanh!",
                    "Bàn không trống", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var confirm = MessageBox.Show($"Bạn xác nhận ngồi tại {tb.TenBan} để bắt đầu gọi món?",
                "Xác nhận chọn bàn", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            var res = await ApiService.PostAsync<SelectTableRequest, TableDto>("api/tables/select", new SelectTableRequest
            {
                MaBan = tb.MaBan,
                MaKH = AppSession.CurrentUser!.UserId
            });

            if (!res.Success || res.Data == null)
            {
                // Xung đột Concurrency (UC05): báo lỗi và làm mới sơ đồ bàn
                MessageBox.Show(res.Message, "Không thể chọn bàn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                await LoadTablesAsync();
                return;
            }

            AppSession.CurrentTableId = res.Data.MaBan;
            AppSession.CurrentTableName = res.Data.TenBan;
            await SignalRService.JoinTableGroupAsync(res.Data.MaBan);

            Hide();
            using var mainForm = new FrmCustomerMain();
            var result = mainForm.ShowDialog();

            await SignalRService.LeaveTableGroupAsync(res.Data.MaBan);
            AppSession.CurrentTableId = null;
            AppSession.CurrentTableName = null;

            // Nếu khách bấm Đăng xuất ở FrmCustomerMain -> đóng luôn màn chọn bàn quay về Login
            if (result == DialogResult.Abort)
            {
                Close();
                return;
            }

            Show();
            await LoadTablesAsync();
        }
    }
}