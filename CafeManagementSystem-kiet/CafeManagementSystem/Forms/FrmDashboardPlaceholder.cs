using CafeManagementSystem.Forms.Manager;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;

namespace CafeManagementSystem.Forms
{
    public class FrmDashboardPlaceholder : Form
    {
        private Label lblPong = null!;

        public FrmDashboardPlaceholder(string signalRStatus)
        {
            DoubleBuffered = true;
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            Text = $"Phiên làm việc — {user.RoleName}";
            ClientSize = new Size(600, 448);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = $"Xin chào, {user.FullName}",
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(26, 12),
                Size = new Size(540, 28)
            });
            header.Controls.Add(new Label
            {
                Text = $"Vai trò: {user.RoleName} (RoleID: {user.RoleId})  •  Thiết bị: {AppSession.DeviceMode}",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(26, 42),
                Size = new Size(540, 20)
            });

            var card = new RoundedPanel
            {
                Location = new Point(24, 92),
                Size = new Size(552, 332),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            card.Controls.Add(new Label
            {
                Text = $"Nhóm SignalR đã tham gia:  {user.SignalRGroup}\n" +
                       $"Trạng thái kết nối:  {signalRStatus}",
                Font = CafeTheme.FontBody(9.8f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(24, 22),
                Size = new Size(504, 72)
            });

            var btnPing = new RoundedButton
            {
                Text = "Test Ping SignalR tới Server",
                Location = new Point(24, 110),
                Size = new Size(270, 44),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnPing.Click += async (s, e) => await SignalRService.SendPingAsync($"{user.FullName} ({AppSession.DeviceMode})");

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Location = new Point(312, 110),
                Size = new Size(140, 44),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 50, 50)
            };
            btnLogout.Click += (s, e) => Close();

            var pongBox = new RoundedPanel
            {
                Location = new Point(24, 174),
                Size = new Size(504, 64),
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal
            };
            lblPong = new Label
            {
                Location = new Point(14, 12),
                Size = new Size(476, 40),
                Font = CafeTheme.FontBody(9.5f),
                ForeColor = CafeTheme.SuccessGreen,
                Text = "Bấm nút 'Test Ping SignalR tới Server' để kiểm chứng truyền tin 2 chiều..."
            };
            pongBox.Controls.Add(lblPong);

            var lblTestPay = new Label
            {
                Text = "Test nhanh Bước 6 (Mã bàn):",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(24, 260),
                AutoSize = true
            };
            var nudTableId = new NumericUpDown
            {
                Location = new Point(230, 256),
                Size = new Size(76, 30),
                Minimum = 1,
                Maximum = 50,
                Value = 1
            };
            var btnOpenPay = new RoundedButton
            {
                Text = "Mở Thanh toán (FrmPaymentDialog)",
                Location = new Point(316, 252),
                Size = new Size(212, 40),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btnOpenPay.Click += (s, e) =>
            {
                using var dlg = new FrmPaymentDialog((int)nudTableId.Value);
                dlg.ShowDialog(this);
            };

            card.Controls.AddRange(new Control[] { btnPing, btnLogout, pongBox, lblTestPay, nudTableId, btnOpenPay });

            SignalRService.OnPongReceived += HandlePong;
            FormClosed += (s, e) => SignalRService.OnPongReceived -= HandlePong;

            Controls.Add(card);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void HandlePong(string msg)
        {
            if (InvokeRequired)
                Invoke(() => lblPong.Text = $"Phản hồi thời gian thực: {msg}");
            else
                lblPong.Text = $"Phản hồi thời gian thực: {msg}";
        }
    }
}