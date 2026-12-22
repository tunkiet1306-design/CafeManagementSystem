using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Auth
{
    public class FrmForgotPassword : Form
    {
        private ModernTextBox txtEmail = null!, txtNewPass = null!;
        private OtpInputControl otpInput = null!;
        private RoundedButton btnSendOtp = null!, btnSave = null!;
        private Label lblTimer = null!;
        private System.Windows.Forms.Timer _countdownTimer = null!;
        private int _secondsLeft = 0;

        public FrmForgotPassword()
        {
            DoubleBuffered = true;
            BuildUI();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = "Khôi phục mật khẩu";
            ClientSize = new Size(490, 470);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = "Khôi phục mật khẩu bằng OTP",
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(28, 14),
                Size = new Size(430, 28)
            });
            header.Controls.Add(new Label
            {
                Text = "Nhập email đã đăng ký để nhận mã xác thực 6 chữ số",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(28, 43),
                Size = new Size(430, 20)
            });

            var card = new RoundedPanel
            {
                Location = new Point(22, 92),
                Size = new Size(446, 356),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            int x = 26, w = 394, y = 22;

            card.Controls.Add(new Label { Text = "Bước 1: Email đã đăng ký", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            txtEmail = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(274, 42), Placeholder = "VD: khach1@gmail.com" };
            btnSendOtp = new RoundedButton
            {
                Text = "Gửi mã OTP",
                Location = new Point(x + 284, y + 24),
                Size = new Size(110, 42),
                BorderRadius = 10,
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(33, 88, 145),
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnSendOtp.Click += BtnSendOtp_Click;
            card.Controls.AddRange(new Control[] { txtEmail, btnSendOtp });

            y += 80;
            card.Controls.Add(new Label { Text = "Bước 2: Nhập mã OTP 6 chữ số", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            lblTimer = new Label
            {
                Text = "Hiệu lực: 02:00",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(x + 210, y),
                Size = new Size(184, 20)
            };
            otpInput = new OtpInputControl { Location = new Point(x, y + 24), Size = new Size(w, 52) };
            card.Controls.AddRange(new Control[] { lblTimer, otpInput });

            y += 90;
            card.Controls.Add(new Label { Text = "Bước 3: Mật khẩu mới (tối thiểu 6 ký tự)", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            txtNewPass = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(w, 42), Placeholder = "Nhập mật khẩu mới...", IsPassword = true };
            card.Controls.Add(txtNewPass);

            y += 84;
            btnSave = new RoundedButton
            {
                Text = "XÁC NHẬN & CẬP NHẬT MẬT KHẨU",
                Location = new Point(x, y),
                Size = new Size(w, 46),
                BorderRadius = 10,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = new Font("Segoe UI", 10.2f, FontStyle.Bold)
            };
            btnSave.Click += BtnSave_Click;
            card.Controls.Add(btnSave);

            _countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _countdownTimer.Tick += (s, e) =>
            {
                _secondsLeft--;
                if (_secondsLeft <= 0)
                {
                    _countdownTimer.Stop();
                    lblTimer.Text = "Mã OTP đã hết hạn";
                    lblTimer.ForeColor = CafeTheme.DangerRed;
                    btnSendOtp.Enabled = true;
                    btnSendOtp.Text = "Gửi lại mã";
                }
                else
                {
                    lblTimer.Text = $"Còn lại: {_secondsLeft / 60:00}:{_secondsLeft % 60:00}";
                    lblTimer.ForeColor = CafeTheme.SuccessGreen;
                }
            };
            FormClosed += (s, e) => _countdownTimer.Dispose();

            Controls.Add(card);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private async void BtnSendOtp_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtEmail.Value))
            {
                MessageBox.Show(this, "Vui lòng nhập Email đã đăng ký.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnSendOtp.Enabled = false;
            btnSendOtp.Text = "Đang gửi...";
            try
            {
                var res = await ApiService.PostAsync<SendOtpRequest, string>("api/auth/send-otp", new SendOtpRequest
                {
                    Email = txtEmail.Value.Trim(),
                    LoaiOTP = "QuenMatKhau"
                });
                if (IsDisposed || !IsHandleCreated) return;

                MessageBox.Show(this, res.Message, res.Success ? "Đã gửi mã OTP" : "Lỗi",
                    MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

                if (res.Success)
                {
                    _secondsLeft = 120;
                    lblTimer.Text = "Còn lại: 02:00";
                    lblTimer.ForeColor = CafeTheme.SuccessGreen;
                    _countdownTimer.Start();
                    otpInput.Clear();
                }
                else
                {
                    btnSendOtp.Enabled = true;
                    btnSendOtp.Text = "Gửi mã OTP";
                }
            }
            catch
            {
                if (!IsDisposed && !btnSendOtp.IsDisposed)
                {
                    btnSendOtp.Enabled = true;
                    btnSendOtp.Text = "Gửi mã OTP";
                }
            }
        }

        private async void BtnSave_Click(object? sender, EventArgs e)
        {
            btnSave.Enabled = false;
            btnSave.Text = "Đang cập nhật...";
            try
            {
                var res = await ApiService.PostAsync<ResetPasswordRequest, string>("api/auth/reset-password", new ResetPasswordRequest
                {
                    Email = txtEmail.Value.Trim(),
                    MaOTP = otpInput.Code,
                    MatKhauMoi = txtNewPass.Value
                });
                if (IsDisposed || !IsHandleCreated) return;

                MessageBox.Show(this, res.Message, res.Success ? "Thành công" : "Thất bại",
                    MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                if (res.Success) Close();
            }
            finally
            {
                if (!IsDisposed && !btnSave.IsDisposed)
                {
                    btnSave.Enabled = true;
                    btnSave.Text = "XÁC NHẬN & CẬP NHẬT MẬT KHẨU";
                }
            }
        }
    }
}