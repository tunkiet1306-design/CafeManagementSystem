using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmSupportDialog : Form
    {
        private readonly CheckBox[] _options;
        private ModernTextBox txtCustom = null!;
        private Label lblSelectedSummary = null!;
        private Label lblInlineStatus = null!;
        private RoundedButton btnSend = null!;

        public FrmSupportDialog()
        {
            DoubleBuffered = true;
            SuspendLayout();

            Text = $"Gọi phục vụ — {AppSession.CurrentTableName}";
            ClientSize = new Size(490, 505);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = $"Gọi nhân viên hỗ trợ ({AppSession.CurrentTableName})",
                Font = CafeTheme.FontHeading(13f),
                ForeColor = Color.White,
                Location = new Point(22, 12),
                AutoSize = true
            });
            header.Controls.Add(new Label
            {
                Text = "Bạn có thể tích chọn nhiều yêu cầu cùng lúc hoặc nhập thêm ghi chú",
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 41),
                AutoSize = true
            });

            var bodyHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(20, 16, 20, 16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            string[] quickTexts =
            {
                "Cho thêm đá",
                "Cho thêm khăn giấy",
                "Cho thêm nước lọc / trà đá",
                "Cho thêm ống hút / muỗng",
                "Lau bàn / dọn bàn giúp mình",
                "Hỏi mật khẩu Wi-Fi",
                "Cần nhân viên hỗ trợ trực tiếp"
            };
            _options = new CheckBox[quickTexts.Length];

            int y = 14;
            card.Controls.Add(new Label
            {
                Text = "Chọn một hoặc nhiều yêu cầu:",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(20, y),
                AutoSize = true
            });
            y += 28;

            for (int i = 0; i < quickTexts.Length; i++)
            {
                _options[i] = new CheckBox
                {
                    Text = quickTexts[i],
                    Location = new Point(22, y),
                    Size = new Size(406, 26),
                    Font = CafeTheme.FontBody(9.6f),
                    ForeColor = CafeTheme.TextPrimary,
                    Cursor = Cursors.Hand
                };
                _options[i].CheckedChanged += (s, e) => UpdateSelectionSummary();
                card.Controls.Add(_options[i]);
                y += 28;
            }

            y += 6;
            card.Controls.Add(new Label
            {
                Text = "Yêu cầu khác (tùy chọn):",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(20, y),
                AutoSize = true
            });

            txtCustom = new ModernTextBox
            {
                Location = new Point(20, y + 24),
                Size = new Size(412, 40),
                Placeholder = "VD: Cho xin thêm 1 ly nhựa, cắm giúp ổ điện..."
            };
            txtCustom.ValueChanged += (s, e) => UpdateSelectionSummary();
            card.Controls.Add(txtCustom);

            lblSelectedSummary = new Label
            {
                Text = "Chưa chọn yêu cầu nào",
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.InfoBlue,
                Location = new Point(20, y + 70),
                Size = new Size(412, 20),
                AutoEllipsis = true
            };
            card.Controls.Add(lblSelectedSummary);

            lblInlineStatus = new Label
            {
                Text = string.Empty,
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.DangerRed,
                Location = new Point(20, y + 90),
                Size = new Size(412, 22),
                AutoEllipsis = true
            };
            card.Controls.Add(lblInlineStatus);

            btnSend = new RoundedButton
            {
                Text = "GỬI YÊU CẦU XUỐNG QUẦY",
                Location = new Point(20, y + 116),
                Size = new Size(412, 44),
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(185, 108, 32),
                Font = CafeTheme.FontBodyBold(10f)
            };
            btnSend.Click += BtnSend_Click;
            card.Controls.Add(btnSend);

            bodyHost.Controls.Add(card);
            Controls.Add(bodyHost);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private List<string> CollectRequests()
        {
            var list = _options
                .Where(c => c.Checked)
                .Select(c => c.Text.Trim())
                .ToList();

            string custom = txtCustom.Value.Trim();
            if (!string.IsNullOrWhiteSpace(custom))
                list.Add(custom);

            return list;
        }

        private void UpdateSelectionSummary()
        {
            var items = CollectRequests();
            lblInlineStatus.Text = string.Empty;
            if (items.Count == 0)
            {
                lblSelectedSummary.Text = "Chưa chọn yêu cầu nào";
                lblSelectedSummary.ForeColor = CafeTheme.TextSecondary;
            }
            else
            {
                lblSelectedSummary.Text = $"Đã chọn {items.Count} yêu cầu: {string.Join(", ", items)}";
                lblSelectedSummary.ForeColor = CafeTheme.SuccessGreen;
            }
        }

        private async void BtnSend_Click(object? sender, EventArgs e)
        {
            var items = CollectRequests();
            if (items.Count == 0)
            {
                lblInlineStatus.Text = "Vui lòng tích chọn ít nhất 1 yêu cầu hoặc nhập ghi chú.";
                return;
            }

            string combined = string.Join(" • ", items);
            if (combined.Length > 450)
            {
                lblInlineStatus.Text = "Nội dung yêu cầu quá dài (tối đa 450 ký tự). Vui lòng rút gọn ghi chú.";
                return;
            }

            btnSend.Enabled = false;
            btnSend.Text = "Đang gửi...";
            lblInlineStatus.Text = string.Empty;
            try
            {
                var res = await ApiService.PostAsync<SupportRequestCreateDto, SupportRequestDto>("api/support/request", new SupportRequestCreateDto
                {
                    MaBan = AppSession.CurrentTableId!.Value,
                    NoiDungYeuCau = combined,
                    DanhSachYeuCau = items
                });

                if (res.Success)
                {
                    NotificationService.Push(
                        "Đã gửi yêu cầu hỗ trợ",
                        $"({AppSession.CurrentTableName}) {combined} — Nhân viên sẽ hỗ trợ ngay!",
                        NotificationKind.Success);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    lblInlineStatus.Text = res.Message;
                    NotificationService.Push("Chưa gửi được yêu cầu hỗ trợ", res.Message, NotificationKind.Warning);
                }
            }
            finally
            {
                if (!IsDisposed && !btnSend.IsDisposed)
                {
                    btnSend.Enabled = true;
                    btnSend.Text = "GỬI YÊU CẦU XUỐNG QUẦY";
                }
            }
        }
    }
}
