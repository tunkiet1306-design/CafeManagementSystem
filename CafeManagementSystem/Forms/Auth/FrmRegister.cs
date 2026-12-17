using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Auth
{
    public class FrmRegister : Form
    {
        private ModernTextBox txtName = null!, txtPhone = null!, txtEmail = null!, txtPass = null!;
        private OtpInputControl otpInput = null!;
        private RoundedButton btnSendOtp = null!, btnConfirm = null!;
        private Label lblTimer = null!;
        private System.Windows.Forms.Timer _countdownTimer = null!;
        private int _secondsLeft = 0;

        public FrmRegister()
        {
            DoubleBuffered = true;
            BuildUI();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = "Đăng ký tài khoản Khách hàng";
            ClientSize = new Size(490, 620);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // Header bar Espresso
            var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = "Tạo tài khoản thành viên mới",
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(28, 14),
                Size = new Size(430, 28)
            });
            header.Controls.Add(new Label
            {
                Text = "Xác thực OTP qua Email • Tích điểm tự động khi gọi món",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(28, 43),
                Size = new Size(430, 20)
            });

            // Main Card
            var card = new RoundedPanel
            {
                Location = new Point(22, 92),
                Size = new Size(446, 506),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            int x = 26, w = 394, y = 20;

            card.Controls.Add(new Label { Text = "Họ và tên", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            txtName = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(w, 42), Placeholder = "VD: Nguyễn Văn A" };
            card.Controls.Add(txtName);

            y += 76;
            card.Controls.Add(new Label { Text = "Số điện thoại", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            txtPhone = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(w, 42), Placeholder = "VD: 0901234567" };
            card.Controls.Add(txtPhone);

            y += 76;
            card.Controls.Add(new Label { Text = "Email nhận mã OTP", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            txtEmail = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(274, 42), Placeholder = "VD: tenban@gmail.com" };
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

            y += 76;
            card.Controls.Add(new Label { Text = "Mật khẩu (tối thiểu 6 ký tự)", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            txtPass = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(w, 42), Placeholder = "Nhập mật khẩu...", IsPassword = true };
            card.Controls.Add(txtPass);

            y += 78;
            card.Controls.Add(new Label { Text = "Mã OTP 6 chữ số", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
            lblTimer = new Label
            {
                Text = "Chưa gửi mã",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(x + 190, y),
                Size = new Size(204, 20)
            };
            otpInput = new OtpInputControl { Location = new Point(x, y + 24), Size = new Size(w, 52) };
            card.Controls.AddRange(new Control[] { lblTimer, otpInput });

            y += 92;
            btnConfirm = new RoundedButton
            {
                Text = "XÁC NHẬN & TẠO TÀI KHOẢN",
                Location = new Point(x, y),
                Size = new Size(w, 46),
                BorderRadius = 10,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
            };
            btnConfirm.Click += BtnConfirm_Click;
            card.Controls.Add(btnConfirm);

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
                    lblTimer.Text = $"Hiệu lực còn: {_secondsLeft / 60:00}:{_secondsLeft % 60:00}";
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
                MessageBox.Show(this, "Vui lòng nhập Email trước khi bấm Gửi mã OTP.", "Thiếu thông tin",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnSendOtp.Enabled = false;
            btnSendOtp.Text = "Đang gửi...";
            try
            {
                var res = await ApiService.PostAsync<SendOtpRequest, string>("api/auth/send-otp", new SendOtpRequest
                {
                    Email = txtEmail.Value.Trim(),
                    SDT = txtPhone.Value.Trim(),
                    LoaiOTP = "DangKy"
                });
                if (IsDisposed || !IsHandleCreated) return;

                MessageBox.Show(this, res.Message, res.Success ? "Đã gửi mã OTP" : "Không thể gửi OTP",
                    MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

                if (res.Success)
                {
                    _secondsLeft = 120;
                    lblTimer.Text = "Hiệu lực còn: 02:00";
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

        private async void BtnConfirm_Click(object? sender, EventArgs e)
        {
            btnConfirm.Enabled = false;
            btnConfirm.Text = "Đang xử lý...";
            try
            {
                var res = await ApiService.PostAsync<RegisterRequest, string>("api/auth/register", new RegisterRequest
                {
                    TenKH = txtName.Value.Trim(),
                    SDT = txtPhone.Value.Trim(),
                    Email = txtEmail.Value.Trim(),
                    MatKhau = txtPass.Value,
                    MaOTP = otpInput.Code
                });
                if (IsDisposed || !IsHandleCreated) return;

                MessageBox.Show(this, res.Message, res.Success ? "Đăng ký thành công" : "Đăng ký thất bại",
                    MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

                if (res.Success) Close();
            }
            finally
            {
                if (!IsDisposed && !btnConfirm.IsDisposed)
                {
                    btnConfirm.Enabled = true;
                    btnConfirm.Text = "XÁC NHẬN & TẠO TÀI KHOẢN";
                }
            }
        }
    }
}