using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmSupportDialog : Form
    {
        private readonly RadioButton[] _options;
        private ModernTextBox txtCustom = null!;
        private RoundedButton btnSend = null!;

        public FrmSupportDialog()
        {
            DoubleBuffered = true;
            SuspendLayout();

            Text = $"Gọi phục vụ — {AppSession.CurrentTableName}";
            ClientSize = new Size(440, 390);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = $"Gọi nhân viên hỗ trợ ({AppSession.CurrentTableName})",
                Font = CafeTheme.FontHeading(13f),
                ForeColor = Color.White,
                Location = new Point(22, 18),
                AutoSize = true
            });

            var card = new RoundedPanel
            {
                Location = new Point(20, 80),
                Size = new Size(400, 290),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            string[] quickTexts = { "Cho thêm đá", "Cho thêm khăn giấy", "Hỏi mật khẩu Wi-Fi", "Cần nhân viên hỗ trợ trực tiếp", "Ghi chú khác:" };
            _options = new RadioButton[quickTexts.Length];

            int y = 18;
            for (int i = 0; i < quickTexts.Length; i++)
            {
                _options[i] = new RadioButton
                {
                    Text = quickTexts[i],
                    Location = new Point(22, y),
                    AutoSize = true,
                    Checked = i == 0
                };
                card.Controls.Add(_options[i]);
                y += 32;
            }

            txtCustom = new ModernTextBox
            {
                Location = new Point(22, y + 2),
                Size = new Size(356, 40),
                Placeholder = "Nhập nội dung cần hỗ trợ thêm..."
            };
            card.Controls.Add(txtCustom);

            btnSend = new RoundedButton
            {
                Text = "GỬI YÊU CẦU XUỐNG QUẦY",
                Location = new Point(22, y + 54),
                Size = new Size(356, 44),
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(185, 108, 32)
            };
            btnSend.Click += BtnSend_Click;
            card.Controls.Add(btnSend);

            Controls.Add(card);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private async void BtnSend_Click(object? sender, EventArgs e)
        {
            var selected = _options.FirstOrDefault(r => r.Checked);
            string content = selected == _options[^1]
                ? txtCustom.Value.Trim()
                : selected?.Text ?? "";

            if (string.IsNullOrWhiteSpace(content))
            {
                MessageBox.Show("Vui lòng nhập nội dung cần hỗ trợ.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnSend.Enabled = false;
            btnSend.Text = "Đang gửi...";
            try
            {
                var res = await ApiService.PostAsync<SupportRequestCreateDto, SupportRequestDto>("api/support/request", new SupportRequestCreateDto
                {
                    MaBan = AppSession.CurrentTableId!.Value,
                    NoiDungYeuCau = content
                });

                MessageBox.Show(res.Message, res.Success ? "Đã gửi yêu cầu" : "Thông báo",
                    MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

                if (res.Success) Close();
            }
            finally
            {
                btnSend.Enabled = true;
                btnSend.Text = "GỬI YÊU CẦU XUỐNG QUẦY";
            }
        }
    }
}