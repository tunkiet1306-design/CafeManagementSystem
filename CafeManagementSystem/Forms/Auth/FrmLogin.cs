using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;
using CafeManagementSystem.Forms.Customer;
using CafeManagementSystem.Forms.Kds;
using CafeManagementSystem.Forms.Manager;

namespace CafeManagementSystem.Forms.Auth
{
    public class FrmLogin : Form
    {
        private Panel pnlLeft = null!;
        private Panel pnlRight = null!;
        private readonly List<Panel> _modeCards = new();
        private int _selectedModeIndex = 0;

        private Label lblRoleBadge = null!;
        private Label lblSubTitle = null!;
        private Label lblIdCaption = null!;
        private ModernTextBox txtIdentifier = null!;
        private ModernTextBox txtPassword = null!;
        private RoundedButton btnLogin = null!;
        private LinkLabel lnkForgot = null!;
        private Panel pnlRegisterRow = null!;
        private Label lblQuickFill = null!;
        private TextBox txtServerUrl = null!;
        private Label lblServerStatus = null!;

        private readonly (string Code, string Title, string Desc, string SampleUser, string SampleHint)[] _modes =
        {
            (DeviceModes.ClientKhachHang, "Client 1 • Khách hàng", "Chọn bàn, xem thực đơn & đặt món tại bàn", "0912345678", "Khách mẫu: 0912345678 / 123456 (bấm để điền nhanh)"),
            (DeviceModes.ClientQuanLy, "Client 2 • Quản lý & Thu ngân", "Sơ đồ bàn, duyệt đơn, thanh toán & quản trị", "admin", "Quầy mẫu: admin / 123456 hoặc thungan / 123456 (bấm để điền)"),
            (DeviceModes.ClientKDS, "Client 3 • Pha chế (KDS)", "Hàng đợi pha chế FIFO & cập nhật hoàn thành", "barista", "Pha chế mẫu: barista / 123456 (bấm để điền nhanh)")
        };

        public FrmLogin()
        {
            DoubleBuffered = true;
            BuildUI();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = "Đăng nhập — Hệ thống Quản lý Quán Cà Phê";
            ClientSize = new Size(920, 590);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.White;
            Font = CafeTheme.FontBody(10f);

            // ================= CỘT TRÁI: HERO BRANDING & CHỌN CHẾ ĐỘ =================
            pnlLeft = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(400, 590),
                BackColor = CafeTheme.EspressoDark
            };
            pnlLeft.Paint += PnlLeft_Paint;

            var lblBrand = new Label
            {
                Text = "CAFE POS SYSTEM",
                Font = new Font("Segoe UI", 18f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(32, 118),
                Size = new Size(340, 34)
            };

            var lblTagline = new Label
            {
                Text = "Kiến trúc Client–Server Internet & LAN • HTTPS • SignalR",
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(9f),
                ForeColor = Color.FromArgb(215, 198, 185),
                BackColor = Color.Transparent,
                Location = new Point(32, 152),
                Size = new Size(340, 22)
            };

            var lblChooseMode = new Label
            {
                Text = "CHỌN PHÂN HỆ MÁY TRẠM",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(32, 198),
                Size = new Size(336, 20)
            };

            pnlLeft.Controls.AddRange(new Control[] { lblBrand, lblTagline, lblChooseMode });

            // 3 thẻ chọn chế độ máy trạm
            int cardY = 226;
            for (int i = 0; i < _modes.Length; i++)
            {
                int idx = i;
                var card = CreateModeCard(idx, _modes[i].Title, _modes[i].Desc, new Point(32, cardY));
                _modeCards.Add(card);
                pnlLeft.Controls.Add(card);
                cardY += 80;
            }

            // Cấu hình địa chỉ Server gọn gàng ở đáy cột trái
            var lblSrv = new Label
            {
                Text = "Máy chủ (Server URL):",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = Color.FromArgb(190, 174, 162),
                BackColor = Color.Transparent,
                Location = new Point(32, 476),
                Size = new Size(180, 18)
            };

            lblServerStatus = new Label
            {
                Text = "Chưa kiểm tra",
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(212, 476),
                Size = new Size(156, 18)
            };

            var srvBox = new RoundedPanel
            {
                Location = new Point(32, 498),
                Size = new Size(246, 38),
                BorderRadius = 8,
                FillColor = Color.FromArgb(58, 39, 30),
                BorderColor = Color.FromArgb(100, 72, 58),
                BorderThickness = 1f
            };
            txtServerUrl = new TextBox
            {
                Text = AppSession.ServerUrl,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(58, 39, 30),
                ForeColor = Color.FromArgb(245, 236, 226),
                Font = CafeTheme.FontBody(9.5f),
                Location = new Point(12, 9),
                Width = 222
            };
            srvBox.Controls.Add(txtServerUrl);

            var btnPingSrv = new RoundedButton
            {
                Text = "Kiểm tra",
                Location = new Point(284, 498),
                Size = new Size(84, 38),
                BorderRadius = 8,
                NormalColor = Color.FromArgb(88, 57, 42),
                HoverColor = CafeTheme.CaramelAccent,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f,
                Font = CafeTheme.FontSmall(8.5f)
            };
            btnPingSrv.Click += async (s, e) => await TestServerConnectionAsync(btnPingSrv);
            pnlLeft.Controls.AddRange(new Control[] { lblSrv, lblServerStatus, srvBox, btnPingSrv });

            // ================= CỘT PHẢI: FORM ĐĂNG NHẬP =================
            pnlRight = new Panel
            {
                Location = new Point(400, 0),
                Size = new Size(520, 590),
                BackColor = Color.White
            };

            int rx = 60;
            int rw = 400;

            lblRoleBadge = new Label
            {
                Location = new Point(rx, 46),
                Size = new Size(250, 28),
                Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold),
                ForeColor = CafeTheme.CoffeePrimary,
                BackColor = Color.FromArgb(248, 238, 228),
                TextAlign = ContentAlignment.MiddleCenter
            };

            var lblWelcome = new Label
            {
                Text = "Đăng nhập hệ thống",
                Font = new Font("Segoe UI", 21f, FontStyle.Bold),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(rx - 2, 86),
                Size = new Size(rw, 40)
            };

            lblSubTitle = new Label
            {
                Font = CafeTheme.FontBody(9.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(rx, 128),
                Size = new Size(rw, 24)
            };

            lblIdCaption = new Label
            {
                Text = "Số điện thoại hoặc Email",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(rx, 174),
                Size = new Size(rw, 22)
            };

            txtIdentifier = new ModernTextBox
            {
                Location = new Point(rx, 200),
                Size = new Size(rw, 46),
                Placeholder = "Nhập số điện thoại hoặc email..."
            };

            var lblPassCaption = new Label
            {
                Text = "Mật khẩu",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(rx, 262),
                Size = new Size(200, 22)
            };

            lnkForgot = new LinkLabel
            {
                Text = "Quên mật khẩu?",
                Font = CafeTheme.FontSmall(9f),
                LinkColor = CafeTheme.CoffeePrimary,
                ActiveLinkColor = CafeTheme.CaramelAccent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(rx + 250, 262),
                Size = new Size(150, 22)
            };
            lnkForgot.Click += (s, e) =>
            {
                txtServerUrl.Text = AppSession.ApplyServerUrl(txtServerUrl.Text, persist: false);
                using var f = new FrmForgotPassword();
                f.ShowDialog(this);
            };

            txtPassword = new ModernTextBox
            {
                Location = new Point(rx, 288),
                Size = new Size(rw, 46),
                Placeholder = "Nhập mật khẩu của bạn...",
                IsPassword = true
            };

            btnLogin = new RoundedButton
            {
                Text = "ĐĂNG NHẬP NGAY",
                Location = new Point(rx, 358),
                Size = new Size(rw, 48),
                BorderRadius = 11,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold)
            };
            btnLogin.Click += BtnLogin_Click;

            // Dòng đăng ký tài khoản mới
            pnlRegisterRow = new Panel
            {
                Location = new Point(rx, 420),
                Size = new Size(rw, 30),
                BackColor = Color.Transparent
            };
            var lblNoAcc = new Label
            {
                Text = "Bạn là khách hàng mới?",
                Font = CafeTheme.FontBody(9.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(62, 4),
                AutoSize = true
            };
            var lnkRegister = new LinkLabel
            {
                Text = "Đăng ký tài khoản",
                Font = CafeTheme.FontBodyBold(9.5f),
                LinkColor = CafeTheme.CoffeePrimary,
                ActiveLinkColor = CafeTheme.CaramelAccent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Location = new Point(216, 4),
                AutoSize = true
            };
            lnkRegister.Click += (s, e) =>
            {
                txtServerUrl.Text = AppSession.ApplyServerUrl(txtServerUrl.Text, persist: false);
                using var f = new FrmRegister();
                f.ShowDialog(this);
            };
            pnlRegisterRow.Controls.AddRange(new Control[] { lblNoAcc, lnkRegister });

            // Thẻ gợi ý tài khoản test mẫu (bấm để điền nhanh)
            var pnlHint = new RoundedPanel
            {
                Location = new Point(rx, 485),
                Size = new Size(rw, 58),
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Cursor = Cursors.Hand
            };
            lblQuickFill = new Label
            {
                Location = new Point(14, 10),
                Size = new Size(rw - 28, 38),
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            EventHandler fillHandler = (s, e) =>
            {
                txtIdentifier.Value = _modes[_selectedModeIndex].SampleUser;
                txtPassword.Value = "123456";
            };
            pnlHint.Click += fillHandler;
            lblQuickFill.Click += fillHandler;
            pnlHint.Controls.Add(lblQuickFill);

            pnlRight.Controls.AddRange(new Control[]
            {
                lblRoleBadge, lblWelcome, lblSubTitle,
                lblIdCaption, txtIdentifier,
                lblPassCaption, lnkForgot, txtPassword,
                btnLogin, pnlRegisterRow, pnlHint
            });

            Controls.Add(pnlRight);
            Controls.Add(pnlLeft);
            AcceptButton = btnLogin;

            SelectMode(0);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private Panel CreateModeCard(int index, string title, string desc, Point location)
        {
            var card = new Panel
            {
                Location = location,
                Size = new Size(336, 68),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand,
                Tag = index
            };

            card.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                bool active = _selectedModeIndex == index;
                var rect = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
                using var path = CafeTheme.CreateRoundedPath(rect, 11);

                using var fill = new SolidBrush(active
                    ? Color.FromArgb(88, 57, 42)
                    : Color.FromArgb(52, 35, 27));
                e.Graphics.FillPath(fill, path);

                using var border = new Pen(active ? CafeTheme.CaramelAccent : Color.FromArgb(78, 56, 45), active ? 1.8f : 1f);
                e.Graphics.DrawPath(border, path);

                if (active)
                {
                    using var accentBar = new SolidBrush(CafeTheme.CaramelAccent);
                    e.Graphics.FillRectangle(accentBar, 4, 14, 4, card.Height - 28);
                }
            };

            var lblT = new Label
            {
                Text = title,
                UseMnemonic = false,
                Font = CafeTheme.FontBodyBold(10f),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(18, 11),
                Size = new Size(305, 22),
                Cursor = Cursors.Hand
            };

            var lblD = new Label
            {
                Text = desc,
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = Color.FromArgb(205, 190, 178),
                BackColor = Color.Transparent,
                Location = new Point(18, 35),
                Size = new Size(305, 20),
                Cursor = Cursors.Hand
            };

            EventHandler click = (s, e) => SelectMode(index);
            card.Click += click;
            lblT.Click += click;
            lblD.Click += click;

            card.Controls.AddRange(new Control[] { lblT, lblD });
            return card;
        }

        private void SelectMode(int index)
        {
            _selectedModeIndex = index;
            foreach (var c in _modeCards) c.Invalidate();

            bool isCustomer = index == 0;
            lnkForgot.Visible = isCustomer;
            pnlRegisterRow.Visible = isCustomer;

            lblRoleBadge.Text = index switch
            {
                0 => "CLIENT 1 • KHÁCH HÀNG TẠI BÀN",
                1 => "CLIENT 2 • QUẦY QUẢN LÝ & THU NGÂN",
                _ => "CLIENT 3 • MÀN HÌNH PHA CHẾ (KDS)"
            };

            lblSubTitle.Text = index switch
            {
                0 => "Đăng nhập bằng SĐT hoặc Email để chọn bàn và đặt món",
                1 => "Đăng nhập tài khoản Quản lý hoặc Thu ngân nội bộ",
                _ => "Đăng nhập tài khoản Pha chế để nhận hàng đợi món"
            };

            lblIdCaption.Text = isCustomer ? "Số điện thoại hoặc Email" : "Tên đăng nhập (Username) hoặc SĐT";
            txtIdentifier.Placeholder = isCustomer ? "VD: 0912345678 hoặc khach1@gmail.com" : "VD: admin, thungan hoặc barista";
            lblQuickFill.Text = $"Tài khoản thử nghiệm:\n{_modes[index].SampleHint}";
        }

        private void PnlLeft_Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using var grad = new LinearGradientBrush(pnlLeft.ClientRectangle,
                CafeTheme.EspressoDark, CafeTheme.EspressoMid, 125f);
            g.FillRectangle(grad, pnlLeft.ClientRectangle);

            // Vòng tròn trang trí mờ sang trọng
            using var decorBrush = new SolidBrush(Color.FromArgb(14, Color.White));
            g.FillEllipse(decorBrush, 240, -60, 240, 240);
            g.FillEllipse(decorBrush, -80, 440, 220, 220);

            CafeTheme.DrawCoffeeLogo(g, 32, 34, 68);
        }

        private async void BtnLogin_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtIdentifier.Value) || string.IsNullOrWhiteSpace(txtPassword.Value))
            {
                MessageBox.Show("Vui lòng nhập đầy đủ tài khoản và mật khẩu.", "Thiếu thông tin",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnLogin.Enabled = false;
            btnLogin.Text = "Đang xác thực...";

            try
            {
                txtServerUrl.Text = AppSession.ApplyServerUrl(txtServerUrl.Text, persist: true);
                AppSession.DeviceMode = _modes[_selectedModeIndex].Code;

                var req = new LoginRequest
                {
                    Identifier = txtIdentifier.Value.Trim(),
                    Password = txtPassword.Value,
                    DeviceMode = AppSession.DeviceMode
                };

                var res = await ApiService.PostAsync<LoginRequest, LoginResponse>("api/auth/login", req);
                if (!res.Success || res.Data == null)
                {
                    MessageBox.Show(res.Message, "Đăng nhập thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                AppSession.CurrentUser = res.Data;
                AppSession.AccessToken = res.Data.AccessToken;

                var (connected, sigMsg) = await SignalRService.ConnectAsync(res.Data.SignalRGroup);
                if (!connected)
                {
                    MessageBox.Show(sigMsg, "Cảnh báo kết nối Real-time", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                Hide();
                if (AppSession.DeviceMode == DeviceModes.ClientKhachHang)
                {
                    while (AppSession.CurrentUser != null)
                    {
                        TableDto? selectedTable;
                        bool startOnTrackingTab;

                        using (var tableForm = new FrmTableSelection())
                        {
                            if (tableForm.ShowDialog() != DialogResult.OK || tableForm.SelectedTable == null)
                                break;

                            selectedTable = tableForm.SelectedTable;
                            startOnTrackingTab = tableForm.StartOnTrackingTab;
                        }

                        AppSession.CurrentTableId = selectedTable.MaBan;
                        AppSession.CurrentTableName = selectedTable.TenBan;
                        await SignalRService.JoinTableGroupAsync(selectedTable.MaBan);

                        DialogResult mainResult;
                        using (var mainForm = new FrmCustomerMain(startOnTrackingTab))
                        {
                            mainResult = mainForm.ShowDialog();
                        }

                        await SignalRService.LeaveTableGroupAsync(selectedTable.MaBan);
                        AppSession.CurrentTableId = null;
                        AppSession.CurrentTableName = null;

                        if (mainResult == DialogResult.Abort)
                            break;
                    }
                }
                else if (AppSession.DeviceMode == DeviceModes.ClientKDS)
                {
                    using var kdsForm = new FrmKdsMain();
                    kdsForm.ShowDialog();
                }
                else
                {
                    using var managerForm = new FrmManagerMain();
                    managerForm.ShowDialog();
                }

                await SignalRService.DisconnectAsync();
                AppSession.Clear();
                txtPassword.ClearValue();
            }
            finally
            {
                btnLogin.Enabled = true;
                btnLogin.Text = "ĐĂNG NHẬP NGAY";
                if (!Visible && !IsDisposed)
                {
                    Show();
                    Activate();
                    Refresh();
                }
            }
        }

        private async Task TestServerConnectionAsync(RoundedButton btn)
        {
            btn.Enabled = false;
            lblServerStatus.Text = "Đang ping...";
            lblServerStatus.ForeColor = CafeTheme.CaramelAccent;
            try
            {
                string url = AppSession.ApplyServerUrl(txtServerUrl.Text, persist: false);
                txtServerUrl.Text = url;
                var res = await ApiService.GetAsync<object>("api/systemtest/ping-db");
                if (res.Success)
                {
                    AppSession.ApplyServerUrl(url, persist: true);
                    bool isHttps = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                    lblServerStatus.Text = isHttps ? "● Cloud HTTPS Online" : "● Server & DB Online";
                    lblServerStatus.ForeColor = Color.FromArgb(110, 231, 183);
                }
                else
                {
                    lblServerStatus.Text = "● Không kết nối được";
                    lblServerStatus.ForeColor = Color.FromArgb(252, 165, 165);
                }
            }
            finally
            {
                btn.Enabled = true;
            }
        }
    }
}