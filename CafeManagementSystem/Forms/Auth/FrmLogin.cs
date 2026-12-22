using CafeManagementSystem.Forms.Customer;
using CafeManagementSystem.Forms.Kds;
using CafeManagementSystem.Forms.Manager;
using CafeManagementSystem.Forms.Staff;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.Forms.Auth
{
    public class FrmLogin : Form
    {
        private Panel pnlLeft = null!;
        private Panel pnlRight = null!;

        private ModernTextBox txtIdentifier = null!;
        private ModernTextBox txtPassword = null!;
        private RoundedButton btnLogin = null!;
        private Label lblConnDot = null!;
        private Label lblConnText = null!;
        private readonly ToolTip _connTooltip = new();

        public FrmLogin()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await CheckServerSilentAsync();
            FormClosed += (s, e) => _connTooltip.Dispose();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = "The UIT Coffee — Đăng nhập";
            ClientSize = new Size(940, 580);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.White;
            Font = CafeTheme.FontBody(10f);

            // ================= CỘT TRÁI: THƯƠNG HIỆU QUÁN CÀ PHÊ HIỆN ĐẠI =================
            pnlLeft = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(410, 580),
                BackColor = CafeTheme.EspressoDark
            };
            pnlLeft.Paint += PnlLeft_Paint;

            var lblBrand = new Label
            {
                Text = "THE UIT COFFEE",
                UseMnemonic = false,
                Font = new Font("Segoe UI", 20f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(34, 122),
                Size = new Size(345, 38)
            };

            var lblTagline = new Label
            {
                Text = "Hương vị nguyên bản  •  Phục vụ thông minh",
                UseMnemonic = false,
                Font = CafeTheme.FontBody(9.6f),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(34, 162),
                Size = new Size(345, 24)
            };

            pnlLeft.Controls.AddRange(new Control[] { lblBrand, lblTagline });

            // 3 điểm nổi bật của hệ thống quán cà phê (vector GDI+ đồng bộ, không dùng emoji)
            var highlights = new (CafeTheme.CafeIconKind Icon, string Title, string Desc)[]
            {
                (CafeTheme.CafeIconKind.Coffee, "Gọi món nhanh tại bàn", "Tùy chọn cỡ ly, mức đá, đường và topping theo đúng gu riêng."),
                (CafeTheme.CafeIconKind.Bolt, "Đồng bộ quầy bar tức thì", "Cập nhật tiến độ pha chế & thời gian dự kiến hoàn thành."),
                (CafeTheme.CafeIconKind.QrCode, "Thanh toán VietQR & Tích điểm", "Quét mã tự động xác nhận và tích lũy hạng thành viên.")
            };

            int hy = 224;
            foreach (var (icon, title, desc) in highlights)
            {
                pnlLeft.Controls.Add(CreateHighlightCard(icon, title, desc, new Point(34, hy)));
                hy += 88;
            }

            // Thanh trạng thái tinh tế & nút cài đặt máy chủ gọn gàng ở góc dưới trái
            var pnlLeftFooter = new Panel
            {
                Location = new Point(34, 522),
                Size = new Size(342, 34),
                BackColor = Color.Transparent
            };

            lblConnDot = new Label
            {
                Text = "●",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = CafeTheme.CaramelAccent,
                BackColor = Color.Transparent,
                Location = new Point(0, 6),
                AutoSize = true
            };

            lblConnText = new Label
            {
                Text = "Đang kết nối máy chủ...",
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = Color.FromArgb(215, 200, 188),
                BackColor = Color.Transparent,
                Location = new Point(18, 7),
                Size = new Size(192, 20)
            };

            var pnlSettingsIcon = new Panel
            {
                Location = new Point(214, 9),
                Size = new Size(16, 16),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            pnlSettingsIcon.Paint += (s, e) =>
            {
                var r = pnlSettingsIcon.ClientRectangle;
                r.Inflate(-1, -1);
                CafeTheme.DrawVectorIcon(e.Graphics, CafeTheme.CafeIconKind.Settings, r, Color.FromArgb(225, 198, 170), 1.6f);
            };
            pnlSettingsIcon.Click += async (s, e) => await OpenServerSettingsAsync();

            var lnkSettings = new LinkLabel
            {
                Text = "Cài đặt máy chủ",
                Font = CafeTheme.FontSmall(8.8f),
                LinkColor = Color.FromArgb(225, 198, 170),
                ActiveLinkColor = Color.White,
                BackColor = Color.Transparent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(232, 7),
                Size = new Size(110, 20)
            };
            lnkSettings.Click += async (s, e) => await OpenServerSettingsAsync();

            pnlLeftFooter.Controls.AddRange(new Control[] { lblConnDot, lblConnText, pnlSettingsIcon, lnkSettings });
            pnlLeft.Controls.Add(pnlLeftFooter);

            // ================= CỘT PHẢI: FORM ĐĂNG NHẬP THỐNG NHẤT =================
            pnlRight = new Panel
            {
                Location = new Point(410, 0),
                Size = new Size(530, 580),
                BackColor = Color.White
            };

            int rx = 65;
            int rw = 400;

            var lblPill = new PillBadge
            {
                Text = "ĐĂNG NHẬP HỆ THỐNG",
                Location = new Point(rx, 58),
                Size = new Size(176, 28),
                Font = new Font("Segoe UI Semibold", 8.2f, FontStyle.Bold)
            };
            lblPill.ApplyTone(CafeTheme.SemanticTone.Warning);

            var lblWelcome = new Label
            {
                Text = "Chào mừng trở lại",
                UseMnemonic = false,
                Font = new Font("Segoe UI", 22f, FontStyle.Bold),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(rx - 2, 98),
                Size = new Size(rw, 42)
            };

            var lblSubTitle = new Label
            {
                Text = "Đăng nhập tài khoản thành viên hoặc nhân viên quán để bắt đầu",
                UseMnemonic = false,
                Font = CafeTheme.FontBody(9.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(rx, 144),
                Size = new Size(rw, 24)
            };

            var lblIdCaption = new Label
            {
                Text = "Tài khoản (Tên đăng nhập, SĐT hoặc Email)",
                UseMnemonic = false,
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(rx, 196),
                Size = new Size(rw, 22)
            };

            txtIdentifier = new ModernTextBox
            {
                Location = new Point(rx, 222),
                Size = new Size(rw, 46),
                Placeholder = "Nhập tên đăng nhập, số điện thoại hoặc email..."
            };

            var lblPassCaption = new Label
            {
                Text = "Mật khẩu",
                UseMnemonic = false,
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(rx, 286),
                Size = new Size(200, 22)
            };

            var lnkForgot = new LinkLabel
            {
                Text = "Quên mật khẩu?",
                Font = CafeTheme.FontSmall(9f),
                LinkColor = CafeTheme.CoffeePrimary,
                ActiveLinkColor = CafeTheme.CaramelAccent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(rx + 250, 286),
                Size = new Size(150, 22)
            };
            lnkForgot.Click += (s, e) =>
            {
                using var f = new FrmForgotPassword();
                f.ShowDialog(this);
            };

            txtPassword = new ModernTextBox
            {
                Location = new Point(rx, 312),
                Size = new Size(rw, 46),
                Placeholder = "Nhập mật khẩu của bạn...",
                IsPassword = true
            };

            btnLogin = new RoundedButton
            {
                Text = "ĐĂNG NHẬP",
                Location = new Point(rx, 384),
                Size = new Size(rw, 48),
                BorderRadius = 11,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold)
            };
            btnLogin.Click += BtnLogin_Click;

            // Đường phân cách mềm
            var pnlDivider = new Panel
            {
                Location = new Point(rx, 452),
                Size = new Size(rw, 16),
                BackColor = Color.Transparent
            };
            pnlDivider.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal, 1f);
                e.Graphics.DrawLine(p, 0, 8, pnlDivider.Width, 8);
            };

            var pnlRegisterRow = new Panel
            {
                Location = new Point(rx, 474),
                Size = new Size(rw, 30),
                BackColor = Color.Transparent
            };
            var lblNoAcc = new Label
            {
                Text = "Bạn là khách hàng mới?",
                UseMnemonic = false,
                Font = CafeTheme.FontBody(9.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(44, 4),
                AutoSize = true
            };
            var lnkRegister = new LinkLabel
            {
                Text = "Đăng ký tài khoản thành viên",
                Font = CafeTheme.FontBodyBold(9.5f),
                LinkColor = CafeTheme.CoffeePrimary,
                ActiveLinkColor = CafeTheme.CaramelAccent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Location = new Point(198, 4),
                AutoSize = true
            };
            lnkRegister.Click += (s, e) =>
            {
                using var f = new FrmRegister();
                f.ShowDialog(this);
            };
            pnlRegisterRow.Controls.AddRange(new Control[] { lblNoAcc, lnkRegister });

            var lblVersion = new Label
            {
                Text = "The UIT Coffee  •  Hệ thống quản lý & đặt món quán cà phê",
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = Color.FromArgb(165, 152, 144),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(rx, 534),
                Size = new Size(rw, 20)
            };

            pnlRight.Controls.AddRange(new Control[]
            {
                lblPill, lblWelcome, lblSubTitle,
                lblIdCaption, txtIdentifier,
                lblPassCaption, lnkForgot, txtPassword,
                btnLogin, pnlDivider, pnlRegisterRow, lblVersion
            });

            Controls.Add(pnlRight);
            Controls.Add(pnlLeft);
            AcceptButton = btnLogin;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private Panel CreateHighlightCard(CafeTheme.CafeIconKind icon, string title, string desc, Point location)
        {
            var card = new Panel
            {
                Location = location,
                Size = new Size(342, 74),
                BackColor = Color.Transparent
            };

            card.Paint += (s, e) =>
            {
                int S(int px) => CafeTheme.Scale(card, px);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
                using var path = CafeTheme.CreateRoundedPath(rect, S(12));
                using var fill = new SolidBrush(Color.FromArgb(56, 38, 29));
                e.Graphics.FillPath(fill, path);
                using var border = new Pen(Color.FromArgb(88, 63, 49), 1f);
                e.Graphics.DrawPath(border, path);

                int badgeSz = S(34);
                var iconBadge = new Rectangle(S(12), (card.Height - badgeSz) / 2, badgeSz, badgeSz);
                using var badgePath = CafeTheme.CreateRoundedPath(iconBadge, S(9));
                using var badgeFill = new SolidBrush(Color.FromArgb(42, CafeTheme.CaramelAccent));
                e.Graphics.FillPath(badgeFill, badgePath);

                int iconInset = S(7);
                var iconRect = new Rectangle(iconBadge.X + iconInset, iconBadge.Y + iconInset, Math.Max(8, badgeSz - iconInset * 2), Math.Max(8, badgeSz - iconInset * 2));
                CafeTheme.DrawVectorIcon(e.Graphics, icon, iconRect, Color.FromArgb(230, 174, 126), 1.8f);
            };

            var lblT = new Label
            {
                Text = title,
                UseMnemonic = false,
                Font = CafeTheme.FontBodyBold(9.8f),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                Location = new Point(56, 12),
                Size = new Size(274, 22)
            };

            var lblD = new Label
            {
                Text = desc,
                UseMnemonic = false,
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = Color.FromArgb(215, 200, 188),
                BackColor = Color.Transparent,
                Location = new Point(56, 35),
                Size = new Size(274, 32)
            };

            card.Controls.AddRange(new Control[] { lblT, lblD });
            return card;
        }

        private void PnlLeft_Paint(object? sender, PaintEventArgs e)
        {
            if (pnlLeft.ClientRectangle.Width <= 0 || pnlLeft.ClientRectangle.Height <= 0)
                return;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using var grad = new LinearGradientBrush(pnlLeft.ClientRectangle,
                CafeTheme.EspressoDark, CafeTheme.EspressoMid, 130f);
            g.FillRectangle(grad, pnlLeft.ClientRectangle);

            // Vòng tròn trang trí mờ ấm áp
            using var decorBrush = new SolidBrush(Color.FromArgb(14, Color.White));
            g.FillEllipse(decorBrush, 250, -70, 250, 250);
            g.FillEllipse(decorBrush, -90, 430, 240, 240);

            using var goldBar = new SolidBrush(CafeTheme.CaramelAccent);
            g.FillRectangle(goldBar, 0, 0, pnlLeft.Width, 4);

            CafeTheme.DrawCoffeeLogo(g, 34, 38, 68);
        }

        private async void BtnLogin_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtIdentifier.Value) || string.IsNullOrWhiteSpace(txtPassword.Value))
            {
                MessageBox.Show(this, "Vui lòng nhập đầy đủ tài khoản và mật khẩu.", "Thiếu thông tin",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnLogin.Enabled = false;
            btnLogin.Text = "Đang đăng nhập...";

            try
            {
                var req = new LoginRequest
                {
                    Identifier = txtIdentifier.Value.Trim(),
                    Password = txtPassword.Value,
                    DeviceMode = DeviceModes.Auto
                };

                var res = await ApiService.PostAsync<LoginRequest, LoginResponse>("api/auth/login", req);
                if (IsDisposed) return;

                if (!res.Success || res.Data == null)
                {
                    MessageBox.Show(this, res.Message, "Đăng nhập không thành công", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                LoginResponse loginData = res.Data;

                // BƯỚC 2: Bắt buộc xác thực khuôn mặt AI cho tài khoản nhân viên trước khi vào hệ thống & tự động vào ca
                if (loginData.RequiresFaceVerification)
                {
                    using var faceDlg = new FrmShiftCheckInDialog(loginData);
                    if (faceDlg.ShowDialog(this) != DialogResult.OK || faceDlg.VerifiedLoginResponse == null)
                    {
                        return;
                    }

                    loginData = faceDlg.VerifiedLoginResponse;
                }

                AppSession.CurrentUser = loginData;
                AppSession.AccessToken = loginData.AccessToken;
                AppSession.IsTakeawayMode = false;
                AppSession.DeviceMode = loginData.RoleId switch
                {
                    0 => DeviceModes.ClientKhachHang,
                    3 => DeviceModes.ClientKDS,
                    _ => DeviceModes.ClientQuanLy
                };

                var (connected, sigMsg) = await SignalRService.ConnectAsync(loginData.SignalRGroup);
                if (IsDisposed) return;

                if (!connected)
                {
                    MessageBox.Show(this, sigMsg, "Cảnh báo kết nối trực tuyến", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                if (!string.IsNullOrWhiteSpace(loginData.AutoCheckInMessage))
                {
                    NotificationService.Push(
                        loginData.AutoCheckedIn ? "Xác thực & Tự động vô ca" : "Xác thực khuôn mặt thành công",
                        loginData.AutoCheckInMessage,
                        NotificationKind.Success);
                }

                Hide();
                if (loginData.RoleId == 0)
                {
                    bool firstTableLoad = true;
                    while (AppSession.CurrentUser != null)
                    {
                        TableDto? selectedTable;
                        bool isTakeaway;
                        bool startOnTrackingTab;

                        using (var tableForm = new FrmTableSelection(allowAutoResume: firstTableLoad))
                        {
                            firstTableLoad = false;
                            if (tableForm.ShowDialog() != DialogResult.OK)
                                break;

                            isTakeaway = tableForm.IsTakeawaySelected;
                            selectedTable = tableForm.SelectedTable;
                            startOnTrackingTab = tableForm.StartOnTrackingTab;

                            if (!isTakeaway && selectedTable == null)
                                break;
                        }

                        AppSession.IsTakeawayMode = isTakeaway;
                        if (isTakeaway)
                        {
                            AppSession.CurrentTableId = null;
                            AppSession.CurrentTableName = "Mang về";
                        }
                        else if (selectedTable != null)
                        {
                            AppSession.CurrentTableId = selectedTable.MaBan;
                            AppSession.CurrentTableName = selectedTable.TenBan;
                            await SignalRService.JoinTableGroupAsync(selectedTable.MaBan);
                        }

                        DialogResult mainResult;
                        bool returnToTableSelection;
                        using (var mainForm = new FrmCustomerMain(startOnTrackingTab, isTakeaway))
                        {
                            mainResult = mainForm.ShowDialog();
                            returnToTableSelection = mainForm.ReturnToTableSelection;
                        }

                        if (!isTakeaway && selectedTable != null)
                        {
                            if (mainResult != DialogResult.OK && mainResult != DialogResult.Abort && !returnToTableSelection)
                            {
                                try
                                {
                                    await ApiService.PostAsync<object, string>($"api/tables/release/{selectedTable.MaBan}", new { });
                                }
                                catch { }
                            }

                            await SignalRService.LeaveTableGroupAsync(selectedTable.MaBan);
                        }

                        AppSession.CurrentTableId = null;
                        AppSession.CurrentTableName = null;
                        AppSession.IsTakeawayMode = false;

                        if (mainResult == DialogResult.Abort || (mainResult != DialogResult.OK && !returnToTableSelection))
                            break;
                    }
                }
                else if (loginData.RoleId == 3)
                {
                    using var kdsForm = new FrmKdsMain();
                    kdsForm.ShowDialog();
                }
                else
                {
                    using var managerForm = new FrmManagerMain();
                    managerForm.ShowDialog();
                }

                try
                {
                    await ApiService.PostAsync<LogoutRequest, string>("api/auth/logout", new LogoutRequest
                    {
                        ConnectionId = SignalRService.Connection?.ConnectionId
                    });
                }
                catch { }

                await SignalRService.DisconnectAsync();
                AppSession.Clear();
                txtPassword.ClearValue();
            }
            catch (Exception ex)
            {
                Program.WriteCrashLog("BtnLogin_Click", ex);
                await SignalRService.DisconnectAsync();
                AppSession.Clear();
                if (!Visible && !IsDisposed)
                {
                    Show();
                    Activate();
                    Refresh();
                }
                if (!IsDisposed)
                {
                    MessageBox.Show(this,
                        $"Không thể mở màn hình chính do lỗi hệ thống:\n{ex.Message}",
                        "Lỗi đăng nhập",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    if (!btnLogin.IsDisposed)
                    {
                        btnLogin.Enabled = true;
                        btnLogin.Text = "ĐĂNG NHẬP";
                    }
                    if (!Visible)
                    {
                        Show();
                        Activate();
                        BringToFront();
                        Refresh();
                    }
                }
            }
        }

        private async Task CheckServerSilentAsync()
        {
            if (IsDisposed) return;
            lblConnDot.ForeColor = CafeTheme.CaramelAccent;
            lblConnText.Text = "Đang kết nối máy chủ...";

            var (healthy, message, rttMs) = await ApiService.CheckHealthWithLatencyAsync();
            if (IsDisposed || !IsHandleCreated) return;

            if (healthy)
            {
                lblConnDot.ForeColor = Color.FromArgb(110, 231, 183);
                lblConnText.Text = $"Trực tuyến  •  {rttMs:0.#} ms";
                _connTooltip.SetToolTip(lblConnText, $"{AppSession.ServerUrl}\n{message}");
            }
            else
            {
                lblConnDot.ForeColor = Color.FromArgb(252, 165, 165);
                lblConnText.Text = "Chưa kết nối được máy chủ";
                _connTooltip.SetToolTip(lblConnText, $"{AppSession.ServerUrl}\n{message}");
            }
        }

        private async Task OpenServerSettingsAsync()
        {
            using var dlg = new FrmServerSettingsDialog(AppSession.ServerUrl);
            if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedUrl))
            {
                AppSession.ApplyServerUrl(dlg.SelectedUrl, persist: true);
                await CheckServerSilentAsync();
            }
        }

        // Hộp thoại Cài đặt máy chủ + Quét UDP LAN Auto-Discovery & đo độ trễ RTT (NT106)
        private sealed class FrmServerSettingsDialog : Form
        {
            private readonly ModernTextBox _txtUrl;
            private readonly Label _lblStatus;
            private readonly RoundedButton _btnScanLan;
            private readonly ListView _lvServers;
            private readonly RoundedButton _btnTest;
            private readonly RoundedButton _btnSave;
            private CancellationTokenSource? _scanCts;

            public string? SelectedUrl { get; private set; }

            public FrmServerSettingsDialog(string currentUrl)
            {
                DoubleBuffered = true;
                SuspendLayout();

                Text = "Cài đặt kết nối máy chủ & Quét mạng LAN (UDP)";
                ClientSize = new Size(580, 466);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = CafeTheme.CreamBg;
                Font = CafeTheme.FontBody(10f);

                var header = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = CafeTheme.EspressoDark };
                header.Controls.Add(new Label
                {
                    Text = "Cài đặt máy chủ kết nối  •  UDP LAN Discovery",
                    Font = CafeTheme.FontHeading(12.5f),
                    ForeColor = Color.White,
                    Location = new Point(22, 16),
                    AutoSize = true
                });

                var lblCap = new Label
                {
                    Text = "Địa chỉ máy chủ (HTTPS Cloud hoặc IP mạng nội bộ):",
                    Font = CafeTheme.FontBodyBold(9.2f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(22, 72),
                    Size = new Size(536, 20)
                };

                _txtUrl = new ModernTextBox
                {
                    Location = new Point(22, 96),
                    Size = new Size(536, 40),
                    Placeholder = "VD: http://192.168.1.10:5000 hoặc https://the-uit-coffee-server.onrender.com"
                };
                _txtUrl.Value = currentUrl;

                _lblStatus = new Label
                {
                    Text = "Nhập địa chỉ máy chủ hoặc bấm Quét LAN (UDP) để tự động tìm CafeServer.",
                    Font = CafeTheme.FontSmall(8.6f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(22, 142),
                    Size = new Size(536, 20),
                    UseMnemonic = false
                };

                var lblLanHeader = new Label
                {
                    Text = $"Máy chủ trong mạng LAN (UDP cổng {UdpDiscoveryConstants.DefaultPort}):",
                    Font = CafeTheme.FontBodyBold(9.0f),
                    ForeColor = CafeTheme.EspressoDark,
                    Location = new Point(22, 174),
                    Size = new Size(282, 22),
                    UseMnemonic = false
                };

                _btnScanLan = new RoundedButton
                {
                    Text = "Quét Server trong mạng LAN (UDP)",
                    Location = new Point(308, 168),
                    Size = new Size(250, 34),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.InfoBlue,
                    HoverColor = Color.FromArgb(30, 88, 148),
                    Font = CafeTheme.FontBodyBold(8.9f),
                    IconKind = CafeTheme.CafeIconKind.Network
                };
                _btnScanLan.Click += async (s, e) => await ScanLanAsync();

                _lvServers = new ListView
                {
                    Location = new Point(22, 210),
                    Size = new Size(536, 168),
                    View = View.Details,
                    FullRowSelect = true,
                    GridLines = true,
                    MultiSelect = false,
                    HideSelection = false,
                    BorderStyle = BorderStyle.FixedSingle,
                    BackColor = Color.White,
                    Font = CafeTheme.FontSmall(9.0f)
                };
                _lvServers.Columns.Add("Dịch vụ / Máy chủ", 174);
                _lvServers.Columns.Add("Địa chỉ IP:Port", 156);
                _lvServers.Columns.Add("Độ trễ (RTT)", 86);
                _lvServers.Columns.Add("Trạng thái", 112);

                _lvServers.SelectedIndexChanged += (s, e) =>
                {
                    if (_lvServers.SelectedItems.Count > 0 && _lvServers.SelectedItems[0].Tag is DiscoveredCafeServer srv)
                    {
                        _txtUrl.Value = srv.BaseUrl;
                        _lblStatus.Text = $"Đã chọn {srv.ServiceName} ({srv.BaseUrl}) • RTT {srv.RttMs:0.#} ms • DB: {srv.DatabaseStatus}";
                        _lblStatus.ForeColor = CafeTheme.EspressoMid;
                    }
                };

                _lvServers.DoubleClick += (s, e) =>
                {
                    if (_lvServers.SelectedItems.Count > 0 && _lvServers.SelectedItems[0].Tag is DiscoveredCafeServer srv)
                    {
                        SelectedUrl = ClientConfigService.NormalizeUrl(srv.BaseUrl);
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                };

                var lblLanHint = new Label
                {
                    Text = "Chọn một máy chủ để điền địa chỉ • Nhấp đúp để kết nối 1 chạm không cần gõ tay IP.",
                    Font = CafeTheme.FontSmall(8.2f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(22, 384),
                    Size = new Size(536, 18),
                    UseMnemonic = false
                };

                _btnTest = new RoundedButton
                {
                    Text = "Kiểm tra kết nối",
                    Location = new Point(22, 412),
                    Size = new Size(158, 40),
                    NormalColor = CafeTheme.EspressoMid,
                    HoverColor = CafeTheme.CoffeePrimary
                };
                _btnTest.Click += async (s, e) => await TestUrlAsync();

                _btnSave = new RoundedButton
                {
                    Text = "Lưu & Kết nối máy chủ",
                    Location = new Point(192, 412),
                    Size = new Size(244, 40),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover
                };
                _btnSave.Click += (s, e) =>
                {
                    SelectedUrl = ClientConfigService.NormalizeUrl(_txtUrl.Value);
                    DialogResult = DialogResult.OK;
                    Close();
                };

                var btnCancel = new RoundedButton
                {
                    Text = "Đóng",
                    Location = new Point(448, 412),
                    Size = new Size(110, 40),
                    NormalColor = Color.FromArgb(140, 128, 120),
                    HoverColor = Color.FromArgb(115, 104, 96)
                };
                btnCancel.Click += (s, e) => Close();

                Controls.AddRange(new Control[]
                {
                    header, lblCap, _txtUrl, _lblStatus,
                    lblLanHeader, _btnScanLan, _lvServers, lblLanHint,
                    _btnTest, _btnSave, btnCancel
                });

                FormClosed += (s, e) =>
                {
                    _scanCts?.Cancel();
                    _scanCts?.Dispose();
                };

                AutoScaleDimensions = new SizeF(96F, 96F);
                AutoScaleMode = AutoScaleMode.Dpi;
                ResumeLayout(false);
                PerformLayout();
            }

            private async Task ScanLanAsync()
            {
                _scanCts?.Cancel();
                _scanCts?.Dispose();
                _scanCts = new CancellationTokenSource();

                _btnScanLan.Enabled = false;
                _btnScanLan.Text = "Đang quét mạng LAN...";
                _lvServers.Items.Clear();
                _lblStatus.Text = $"Đang phát gói tin UDP Broadcast tới cổng {UdpDiscoveryConstants.DefaultPort}...";
                _lblStatus.ForeColor = CafeTheme.InfoBlue;

                try
                {
                    var servers = await UdpDiscoveryClient.DiscoverServersAsync(
                        UdpDiscoveryConstants.DefaultPort,
                        timeoutMs: 1800,
                        cancellationToken: _scanCts.Token);

                    if (IsDisposed) return;

                    _lvServers.BeginUpdate();
                    try
                    {
                        foreach (var srv in servers)
                        {
                            string displayName = string.IsNullOrWhiteSpace(srv.MachineName)
                                ? srv.ServiceName
                                : $"{srv.ServiceName} ({srv.MachineName})";
                            string statusText = string.Equals(srv.HealthStatus, "Healthy", StringComparison.OrdinalIgnoreCase)
                                ? "● Sẵn sàng"
                                : "▲ DB gián đoạn";

                            var item = new ListViewItem(displayName) { Tag = srv };
                            item.SubItems.Add($"{srv.IpAddress}:{srv.HttpPort}");
                            item.SubItems.Add($"{srv.RttMs:0.#} ms");
                            item.SubItems.Add(statusText);
                            item.ForeColor = string.Equals(srv.HealthStatus, "Healthy", StringComparison.OrdinalIgnoreCase)
                                ? CafeTheme.TextPrimary
                                : CafeTheme.WarningAmber;
                            _lvServers.Items.Add(item);
                        }
                    }
                    finally
                    {
                        _lvServers.EndUpdate();
                    }

                    if (servers.Count > 0)
                    {
                        _lvServers.Items[0].Selected = true;
                        _lblStatus.Text = $"✓ Tìm thấy {servers.Count} máy chủ CafeServer trong mạng LAN (nhấp đúp để kết nối 1 chạm).";
                        _lblStatus.ForeColor = CafeTheme.SuccessGreen;
                    }
                    else
                    {
                        _lblStatus.Text = "Không tìm thấy CafeServer nào qua UDP Broadcast (kiểm tra Server đã chạy hoặc Firewall cổng UDP 5001).";
                        _lblStatus.ForeColor = CafeTheme.WarningAmber;
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                    {
                        _lblStatus.Text = $"✕ Lỗi quét UDP LAN: {ex.Message}";
                        _lblStatus.ForeColor = CafeTheme.DangerRed;
                    }
                }
                finally
                {
                    if (!_btnScanLan.IsDisposed)
                    {
                        _btnScanLan.Enabled = true;
                        _btnScanLan.Text = "Quét Server trong mạng LAN (UDP)";
                    }
                }
            }

            private async Task TestUrlAsync()
            {
                _btnTest.Enabled = false;
                _lblStatus.Text = "Đang kiểm tra kết nối HTTP tới máy chủ...";
                _lblStatus.ForeColor = CafeTheme.InfoBlue;

                try
                {
                    string testUrl = ClientConfigService.NormalizeUrl(_txtUrl.Value);
                    _txtUrl.Value = testUrl;
                    var (healthy, message, _) = await ApiService.CheckHealthWithLatencyAsync(testUrl);
                    if (IsDisposed) return;

                    if (healthy)
                    {
                        _lblStatus.Text = $"✓ {message}";
                        _lblStatus.ForeColor = CafeTheme.SuccessGreen;
                    }
                    else
                    {
                        _lblStatus.Text = $"✕ {message}";
                        _lblStatus.ForeColor = CafeTheme.DangerRed;
                    }
                }
                finally
                {
                    if (!_btnTest.IsDisposed) _btnTest.Enabled = true;
                }
            }
        }
    }
}
