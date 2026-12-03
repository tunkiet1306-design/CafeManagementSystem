using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using QRCoder;
using System.Diagnostics;

namespace CafeManagementSystem.Forms.Manager
{
    public class FrmPaymentDialog : Form
    {
        private readonly int _maBan;

        private Label lblHeaderSub = null!;
        private Label lblCustomerInfo = null!;
        private CheckBox chkSplitMode = null!;
        private DataGridView dgvItems = null!;

        private ModernTextBox txtVoucher = null!;
        private RoundedButton btnApplyVoucher = null!;
        private RoundedButton btnClearVoucher = null!;
        private Label lblVoucherStatus = null!;

        private NumericUpDown nudPoints = null!;
        private RoundedButton btnMaxPoints = null!;
        private Label lblPointHint = null!;

        private Label lblTamTinh = null!;
        private Label lblGiamVoucher = null!;
        private Label lblGiamDiem = null!;
        private Label lblTongThanhToan = null!;

        // Cột phải: Phương thức thanh toán
        private RoundedButton btnMethodCash = null!;
        private RoundedButton btnMethodVnPay = null!;
        private Panel pnlCash = null!;
        private Panel pnlVnPay = null!;

        private ModernTextBox txtCashGiven = null!;
        private Label lblChangeAmount = null!;
        private RoundedButton btnConfirmCash = null!;

        private PictureBox picQr = null!;
        private Label lblVnPayAmount = null!;
        private Label lblVnPayStatus = null!;
        private RoundedButton btnCreateQr = null!;
        private RoundedButton btnOpenSandbox = null!;
        private RoundedButton btnConfirmDemo = null!;

        private CheckBox chkAutoPrint = null!;

        private BillSummaryDto? _bill;
        private ApplyVoucherResponse? _appliedVoucher;
        private bool _isVnPayMode;
        private string? _currentTxnRef;
        private string? _currentPaymentUrl;
        private Bitmap? _qrBitmap;

        public CheckoutResultDto? LastReceipt { get; private set; }

        public FrmPaymentDialog(int maBan)
        {
            _maBan = maBan;
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadBillAsync();
            SignalRService.OnPaymentSuccess += HandlePaymentSuccessSignalR;
            FormClosed += (s, e) =>
            {
                SignalRService.OnPaymentSuccess -= HandlePaymentSuccessSignalR;
                _qrBitmap?.Dispose();
                _qrBitmap = null;
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = $"Thanh toán bàn #{_maBan} — The UIT Coffee";
            ClientSize = new Size(1080, 720);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // ================= HEADER =================
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = "THANH TOÁN HÓA ĐƠN & IN BILL 80MM",
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(24, 11),
                AutoSize = true
            });
            lblHeaderSub = new Label
            {
                Text = $"Đang tải thông tin bàn #{_maBan}...",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(24, 41),
                Size = new Size(780, 22)
            };
            var btnReload = new RoundedButton
            {
                Text = "Tải lại",
                Location = new Point(952, 17),
                Size = new Size(104, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f
            };
            btnReload.Click += async (s, e) => await LoadBillAsync();
            header.Controls.AddRange(new Control[] { lblHeaderSub, btnReload });

            // ================= CỘT TRÁI: CHI TIẾT BILL + VOUCHER + CRM =================
            var leftCard = new RoundedPanel
            {
                Location = new Point(18, 88),
                Size = new Size(600, 614),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            lblCustomerInfo = new Label
            {
                Text = "Khách hàng: ...",
                Font = CafeTheme.FontBodyBold(9.8f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(18, 14),
                Size = new Size(320, 24)
            };

            chkSplitMode = new CheckBox
            {
                Text = "Tách món thanh toán",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.InfoBlue,
                Location = new Point(352, 13),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            chkSplitMode.CheckedChanged += (s, e) => OnSplitModeToggled();

            dgvItems = new DataGridView
            {
                Location = new Point(18, 46),
                Size = new Size(564, 246),
                BackgroundColor = CafeTheme.SoftInputBg,
                BorderStyle = BorderStyle.FixedSingle,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Font = CafeTheme.FontSmall(9f)
            };
            dgvItems.EnableHeadersVisualStyles = false;
            dgvItems.ColumnHeadersDefaultCellStyle.BackColor = CafeTheme.EspressoDark;
            dgvItems.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            dgvItems.ColumnHeadersDefaultCellStyle.Font = CafeTheme.FontBodyBold(9f);
            dgvItems.ColumnHeadersHeight = 32;
            dgvItems.RowTemplate.Height = 34;

            dgvItems.Columns.Add(new DataGridViewCheckBoxColumn { Name = "ColSelect", HeaderText = "Chọn", FillWeight = 10, Visible = false });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColName", HeaderText = "Món & Tùy chọn", FillWeight = 44, ReadOnly = true });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColPrice", HeaderText = "Đơn giá", FillWeight = 16, ReadOnly = true });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColQty", HeaderText = "SL", FillWeight = 10, ReadOnly = true });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColSplitQty", HeaderText = "SL tách", FillWeight = 12, Visible = false });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTotal", HeaderText = "Thành tiền", FillWeight = 18, ReadOnly = true });

            dgvItems.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (dgvItems.IsCurrentCellDirty && dgvItems.CurrentCell is DataGridViewCheckBoxCell)
                    dgvItems.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            dgvItems.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0 && chkSplitMode.Checked)
                {
                    ValidateSplitCell(e.RowIndex);
                    RecalcSummary();
                }
            };

            // Khu vực Voucher
            int y = 304;
            leftCard.Controls.Add(new Label
            {
                Text = "Mã khuyến mãi (Voucher — VD: WELCOME10, VIP20)",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(18, y),
                AutoSize = true
            });
            txtVoucher = new ModernTextBox
            {
                Location = new Point(18, y + 22),
                Size = new Size(340, 40),
                Placeholder = "Nhập mã giảm giá..."
            };
            btnApplyVoucher = new RoundedButton
            {
                Text = "Áp dụng",
                Location = new Point(366, y + 22),
                Size = new Size(112, 40),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnApplyVoucher.Click += async (s, e) => await ApplyVoucherAsync();

            btnClearVoucher = new RoundedButton
            {
                Text = "Bỏ mã",
                Location = new Point(486, y + 22),
                Size = new Size(96, 40),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnClearVoucher.Click += (s, e) =>
            {
                _appliedVoucher = null;
                txtVoucher.ClearValue();
                lblVoucherStatus.Text = "Chưa áp dụng mã khuyến mãi.";
                lblVoucherStatus.ForeColor = CafeTheme.TextSecondary;
                RecalcSummary();
            };

            lblVoucherStatus = new Label
            {
                Text = "Chưa áp dụng mã khuyến mãi.",
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(18, y + 66),
                Size = new Size(564, 18)
            };

            // Khu vực Điểm CRM
            y += 92;
            leftCard.Controls.Add(new Label
            {
                Text = "Quy đổi điểm tích lũy CRM (1 điểm = 1.000 đ)",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(18, y),
                AutoSize = true
            });

            nudPoints = new NumericUpDown
            {
                Location = new Point(18, y + 24),
                Size = new Size(140, 32),
                Minimum = 0,
                Maximum = 0,
                Font = CafeTheme.FontBodyBold(10.5f)
            };
            nudPoints.ValueChanged += (s, e) => RecalcSummary();

            btnMaxPoints = new RoundedButton
            {
                Text = "Dùng tối đa",
                Location = new Point(168, y + 21),
                Size = new Size(118, 34),
                NormalColor = CafeTheme.CaramelAccent,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btnMaxPoints.Click += (s, e) => ApplyMaxPoints();

            lblPointHint = new Label
            {
                Text = "Khách hiện có 0 điểm",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(296, y + 28),
                Size = new Size(286, 22)
            };

            // Bảng tổng kết tiền
            var sumBox = new RoundedPanel
            {
                Location = new Point(18, 466),
                Size = new Size(564, 132),
                BorderRadius = 12,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal
            };

            lblTamTinh = CreateSummaryRow(sumBox, "Tạm tính tiền món:", "0 đ", 12, CafeTheme.FontBody(10f), CafeTheme.TextPrimary);
            lblGiamVoucher = CreateSummaryRow(sumBox, "Giảm giá Voucher:", "-0 đ", 38, CafeTheme.FontBody(10f), CafeTheme.SuccessGreen);
            lblGiamDiem = CreateSummaryRow(sumBox, "Giảm điểm tích lũy CRM:", "-0 đ", 64, CafeTheme.FontBody(10f), CafeTheme.SuccessGreen);

            var line = new Panel { Location = new Point(14, 90), Size = new Size(536, 1), BackColor = CafeTheme.BorderNormal };
            sumBox.Controls.Add(line);

            lblTongThanhToan = CreateSummaryRow(sumBox, "TỔNG CẦN THANH TOÁN:", "0 đ", 96, CafeTheme.FontHeading(13f), CafeTheme.DangerRed);

            leftCard.Controls.AddRange(new Control[]
            {
                lblCustomerInfo, chkSplitMode, dgvItems,
                txtVoucher, btnApplyVoucher, btnClearVoucher, lblVoucherStatus,
                nudPoints, btnMaxPoints, lblPointHint, sumBox
            });

            // ================= CỘT PHẢI: PHƯƠNG THỨC THANH TOÁN =================
            var rightCard = new RoundedPanel
            {
                Location = new Point(634, 88),
                Size = new Size(428, 614),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            rightCard.Controls.Add(new Label
            {
                Text = "CHỌN PHƯƠNG THỨC THANH TOÁN",
                Font = CafeTheme.FontSubHeading(11f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(20, 16),
                AutoSize = true
            });

            btnMethodCash = new RoundedButton
            {
                Text = "TIỀN MẶT",
                Location = new Point(20, 48),
                Size = new Size(188, 42),
                BorderRadius = 10
            };
            btnMethodCash.Click += (s, e) => SwitchPaymentMethod(false);

            btnMethodVnPay = new RoundedButton
            {
                Text = "VNPAY QR",
                Location = new Point(220, 48),
                Size = new Size(188, 42),
                BorderRadius = 10
            };
            btnMethodVnPay.Click += (s, e) => SwitchPaymentMethod(true);

            // Panel Tiền mặt
            pnlCash = new Panel { Location = new Point(20, 106), Size = new Size(388, 444), BackColor = Color.Transparent };
            pnlCash.Controls.Add(new Label
            {
                Text = "Tiền khách đưa (VNĐ)",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 4),
                AutoSize = true
            });
            txtCashGiven = new ModernTextBox
            {
                Location = new Point(0, 28),
                Size = new Size(388, 44),
                Placeholder = "Nhập số tiền khách đưa..."
            };
            txtCashGiven.ValueChanged += (s, e) => UpdateChangeLabel();
            pnlCash.Controls.Add(txtCashGiven);

            // Các nút mệnh giá nhanh
            int[] quickValues = { 0, 50000, 100000, 200000, 500000 };
            string[] quickLabels = { "Đủ tiền", "50.000", "100.000", "200.000", "500.000" };
            int qx = 0, qy = 84;
            for (int i = 0; i < quickValues.Length; i++)
            {
                int val = quickValues[i];
                var btnQ = new RoundedButton
                {
                    Text = quickLabels[i],
                    Location = new Point(qx, qy),
                    Size = new Size(122, 36),
                    BorderRadius = 8,
                    NormalColor = CafeTheme.CreamBg,
                    HoverColor = CafeTheme.BorderNormal,
                    ForeColor = CafeTheme.EspressoDark,
                    BorderColor = CafeTheme.BorderNormal,
                    BorderThickness = 1f,
                    Font = CafeTheme.FontBodyBold(9f)
                };
                btnQ.Click += (s, e) =>
                {
                    decimal due = GetCurrentPayableAmount();
                    txtCashGiven.Value = (val == 0 ? due : val).ToString("0");
                };
                pnlCash.Controls.Add(btnQ);
                qx += 133;
                if (i == 2) { qx = 0; qy += 44; }
            }

            var changeBox = new RoundedPanel
            {
                Location = new Point(0, 192),
                Size = new Size(388, 76),
                BorderRadius = 12,
                FillColor = CafeTheme.SoftInputBg,
                BorderColor = CafeTheme.BorderNormal
            };
            changeBox.Controls.Add(new Label
            {
                Text = "TIỀN THỐI LẠI CHO KHÁCH",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(16, 10),
                AutoSize = true
            });
            lblChangeAmount = new Label
            {
                Text = "0 đ",
                Font = CafeTheme.FontHeading(17f),
                ForeColor = CafeTheme.SuccessGreen,
                Location = new Point(16, 32),
                Size = new Size(356, 34)
            };
            changeBox.Controls.Add(lblChangeAmount);
            pnlCash.Controls.Add(changeBox);

            btnConfirmCash = new RoundedButton
            {
                Text = "XÁC NHẬN THANH TOÁN & IN BILL",
                Location = new Point(0, 382),
                Size = new Size(388, 52),
                BorderRadius = 11,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10.8f, FontStyle.Bold)
            };
            btnConfirmCash.Click += async (s, e) => await ConfirmCashCheckoutAsync();
            pnlCash.Controls.Add(btnConfirmCash);

            // Panel VNPAY QR
            pnlVnPay = new Panel { Location = new Point(20, 106), Size = new Size(388, 444), BackColor = Color.Transparent, Visible = false };

            lblVnPayAmount = new Label
            {
                Text = "Số tiền thanh toán: 0 đ",
                Font = CafeTheme.FontSubHeading(11.5f),
                ForeColor = CafeTheme.InfoBlue,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(0, 4),
                Size = new Size(388, 28)
            };

            var qrFrame = new RoundedPanel
            {
                Location = new Point(74, 38),
                Size = new Size(240, 240),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            picQr = new PictureBox
            {
                Location = new Point(12, 12),
                Size = new Size(216, 216),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.White
            };
            qrFrame.Controls.Add(picQr);

            lblVnPayStatus = new Label
            {
                Text = "Bấm 'Tạo mã QR VNPAY' để sinh mã thanh toán.",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(0, 286),
                Size = new Size(388, 36)
            };

            btnCreateQr = new RoundedButton
            {
                Text = "Tạo mã QR VNPAY",
                Location = new Point(0, 330),
                Size = new Size(188, 42),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Font = CafeTheme.FontBodyBold(9.5f)
            };
            btnCreateQr.Click += async (s, e) => await CreateVnPayQrAsync();

            btnOpenSandbox = new RoundedButton
            {
                Text = "Mở Web VNPAY",
                Location = new Point(200, 330),
                Size = new Size(188, 42),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(9.5f),
                Enabled = false
            };
            btnOpenSandbox.Click += (s, e) => OpenVnPayBrowser();

            btnConfirmDemo = new RoundedButton
            {
                Text = "XÁC NHẬN ĐÃ CHUYỂN KHOẢN (DEMO / VIETQR)",
                Location = new Point(0, 384),
                Size = new Size(388, 50),
                BorderRadius = 11,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold)
            };
            btnConfirmDemo.Click += async (s, e) => await ConfirmVnPayDemoAsync();

            pnlVnPay.Controls.AddRange(new Control[]
            {
                lblVnPayAmount, qrFrame, lblVnPayStatus, btnCreateQr, btnOpenSandbox, btnConfirmDemo
            });

            chkAutoPrint = new CheckBox
            {
                Text = "Tự động mở xem trước in hóa đơn 80mm sau khi thanh toán",
                Checked = true,
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(20, 566),
                Size = new Size(388, 28)
            };

            rightCard.Controls.AddRange(new Control[] { btnMethodCash, btnMethodVnPay, pnlCash, pnlVnPay, chkAutoPrint });

            Controls.AddRange(new Control[] { leftCard, rightCard, header });
            SwitchPaymentMethod(false);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private static Label CreateSummaryRow(Control parent, string caption, string initialValue, int y, Font font, Color valueColor)
        {
            parent.Controls.Add(new Label
            {
                Text = caption,
                Font = font,
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(14, y),
                Size = new Size(310, 24)
            });

            var lblVal = new Label
            {
                Text = initialValue,
                Font = font,
                ForeColor = valueColor,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(330, y),
                Size = new Size(220, 24)
            };
            parent.Controls.Add(lblVal);
            return lblVal;
        }

        private async Task LoadBillAsync()
        {
            var res = await ApiService.GetAsync<BillSummaryDto>($"api/payment/bill-by-table/{_maBan}");
            if (IsDisposed || !IsHandleCreated) return;

            if (!res.Success || res.Data == null)
            {
                MessageBox.Show(res.Message, "Không thể mở hóa đơn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (IsHandleCreated) BeginInvoke(Close);
                return;
            }

            _bill = res.Data;
            _appliedVoucher = null;
            _currentTxnRef = null;
            _currentPaymentUrl = null;
            picQr.Image = null;
            btnOpenSandbox.Enabled = false;

            Text = $"Thanh toán {_bill.TenBan} — The UIT Coffee";
            lblHeaderSub.Text = $"{_bill.TenBan}  •  Gồm {string.Join(", ", _bill.OrderIds.Select(x => $"Đơn #{x}"))}";
            lblCustomerInfo.Text = _bill.MaKH.HasValue
                ? $"Khách: {_bill.TenKH} ({_bill.HangThanhVien})"
                : "Khách: Khách lẻ (không tích điểm)";

            nudPoints.Minimum = 0;
            nudPoints.Maximum = _bill.DiemTichLuy;
            nudPoints.Value = 0;
            nudPoints.Enabled = _bill.MaKH.HasValue && _bill.DiemTichLuy > 0;
            btnMaxPoints.Enabled = nudPoints.Enabled;
            lblPointHint.Text = _bill.MaKH.HasValue
                ? $"Khách hiện có {_bill.DiemTichLuy} điểm (tối đa giảm {_bill.DiemTichLuy * 1000:N0} đ)"
                : "Khách lẻ không có điểm tích lũy";

            PopulateItemsGrid();
            RecalcSummary();
        }

        private void PopulateItemsGrid()
        {
            dgvItems.Rows.Clear();
            if (_bill == null) return;

            foreach (var item in _bill.Items)
            {
                string display = string.IsNullOrWhiteSpace(item.GhiChu)
                    ? item.TenMon
                    : $"{item.TenMon} ({item.GhiChu})";

                int rowIdx = dgvItems.Rows.Add(
                    false,
                    display,
                    $"{item.DonGia + item.GiaTopping:N0}",
                    item.SoLuong,
                    item.SoLuong,
                    $"{item.ThanhTien:N0} đ");
                dgvItems.Rows[rowIdx].Tag = item;
            }
        }

        private void OnSplitModeToggled()
        {
            bool split = chkSplitMode.Checked;
            dgvItems.Columns["ColSelect"]!.Visible = split;
            dgvItems.Columns["ColSplitQty"]!.Visible = split;
            dgvItems.Columns["ColSplitQty"]!.ReadOnly = !split;
            dgvItems.ReadOnly = !split;

            if (split)
            {
                foreach (DataGridViewColumn col in dgvItems.Columns)
                    col.ReadOnly = col.Name != "ColSelect" && col.Name != "ColSplitQty";
            }

            _appliedVoucher = null;
            lblVoucherStatus.Text = "Vui lòng bấm 'Áp dụng' lại nếu dùng Voucher cho phần thanh toán.";
            lblVoucherStatus.ForeColor = CafeTheme.TextSecondary;
            RecalcSummary();
        }

        private void ValidateSplitCell(int rowIndex)
        {
            var row = dgvItems.Rows[rowIndex];
            if (row.Tag is not BillLineItemDto item) return;

            if (!int.TryParse(row.Cells["ColSplitQty"].Value?.ToString(), out int splitQty) || splitQty < 1)
                splitQty = 1;
            if (splitQty > item.SoLuong)
                splitQty = item.SoLuong;

            if (row.Cells["ColSplitQty"].Value?.ToString() != splitQty.ToString())
                row.Cells["ColSplitQty"].Value = splitQty;
        }

        private List<SplitBillItemRequest> GetSelectedSplitItems()
        {
            var list = new List<SplitBillItemRequest>();
            if (!chkSplitMode.Checked) return list;
            dgvItems.EndEdit();

            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                bool selected = row.Cells["ColSelect"].Value is bool b && b;
                if (!selected || row.Tag is not BillLineItemDto item) continue;

                int qty = int.TryParse(row.Cells["ColSplitQty"].Value?.ToString(), out int q) ? q : item.SoLuong;
                qty = Math.Clamp(qty, 1, item.SoLuong);
                list.Add(new SplitBillItemRequest { MaCTHD = item.MaCTHD, SoLuongTach = qty });
            }
            return list;
        }

        private decimal GetCurrentTamTinh()
        {
            if (_bill == null) return 0m;
            if (!chkSplitMode.Checked) return _bill.TamTinh;

            decimal sum = 0;
            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                bool selected = row.Cells["ColSelect"].Value is bool b && b;
                if (!selected || row.Tag is not BillLineItemDto item) continue;
                int qty = int.TryParse(row.Cells["ColSplitQty"].Value?.ToString(), out int q) ? q : item.SoLuong;
                qty = Math.Clamp(qty, 1, item.SoLuong);
                sum += (item.DonGia + item.GiaTopping) * qty;
            }
            return sum;
        }

        private decimal GetCurrentPayableAmount()
        {
            decimal tamTinh = GetCurrentTamTinh();
            decimal giamVoucher = CalculateVoucherDiscount(tamTinh);
            decimal afterVoucher = Math.Max(0m, tamTinh - giamVoucher);
            decimal giamDiem = Math.Min(afterVoucher, (int)nudPoints.Value * 1000m);
            return Math.Max(0m, afterVoucher - giamDiem);
        }

        private decimal CalculateVoucherDiscount(decimal tamTinh)
        {
            if (_appliedVoucher == null || tamTinh < _appliedVoucher.DonToiThieu)
                return 0m;
            return Math.Round(tamTinh * _appliedVoucher.PhanTramGiam / 100m, 0, MidpointRounding.AwayFromZero);
        }

        private void RecalcSummary()
        {
            decimal tamTinh = GetCurrentTamTinh();
            decimal giamVoucher = CalculateVoucherDiscount(tamTinh);
            decimal afterVoucher = Math.Max(0m, tamTinh - giamVoucher);
            decimal giamDiem = Math.Min(afterVoucher, (int)nudPoints.Value * 1000m);
            decimal total = Math.Max(0m, afterVoucher - giamDiem);

            lblTamTinh.Text = $"{tamTinh:N0} đ";
            lblGiamVoucher.Text = $"-{giamVoucher:N0} đ";
            lblGiamDiem.Text = $"-{giamDiem:N0} đ";
            lblTongThanhToan.Text = $"{total:N0} đ";
            lblVnPayAmount.Text = $"Số tiền thanh toán: {total:N0} đ";

            if (string.IsNullOrWhiteSpace(txtCashGiven.Value))
                txtCashGiven.Placeholder = $"{total:0}";

            // Nếu số tiền thay đổi sau khi đã tạo QR VNPAY -> hủy QR cũ tránh lệch số tiền
            if (!string.IsNullOrWhiteSpace(_currentTxnRef))
            {
                _currentTxnRef = null;
                _currentPaymentUrl = null;
                picQr.Image = null;
                btnOpenSandbox.Enabled = false;
                lblVnPayStatus.Text = "Số tiền vừa thay đổi — vui lòng bấm 'Tạo mã QR VNPAY' lại.";
                lblVnPayStatus.ForeColor = CafeTheme.WarningAmber;
            }

            UpdateChangeLabel();
        }

        private void UpdateChangeLabel()
        {
            decimal due = GetCurrentPayableAmount();
            string cleaned = txtCashGiven.Value
                .Replace(",", "")
                .Replace(".", "")
                .Replace("đ", "")
                .Replace("d", "")
                .Replace(" ", "")
                .Trim();
            if (!decimal.TryParse(cleaned, out decimal given))
            {
                lblChangeAmount.Text = "0 đ";
                lblChangeAmount.ForeColor = CafeTheme.TextSecondary;
                return;
            }

            decimal diff = given - due;
            if (diff < 0)
            {
                lblChangeAmount.Text = $"Thiếu {Math.Abs(diff):N0} đ";
                lblChangeAmount.ForeColor = CafeTheme.DangerRed;
            }
            else
            {
                lblChangeAmount.Text = $"{diff:N0} đ";
                lblChangeAmount.ForeColor = CafeTheme.SuccessGreen;
            }
        }

        private void ApplyMaxPoints()
        {
            if (_bill == null || !_bill.MaKH.HasValue) return;
            decimal tamTinh = GetCurrentTamTinh();
            decimal afterVoucher = Math.Max(0m, tamTinh - CalculateVoucherDiscount(tamTinh));
            int maxByBill = (int)Math.Floor(afterVoucher / 1000m);
            nudPoints.Value = Math.Min(_bill.DiemTichLuy, maxByBill);
        }

        private void SwitchPaymentMethod(bool isVnPay)
        {
            _isVnPayMode = isVnPay;
            pnlCash.Visible = !isVnPay;
            pnlVnPay.Visible = isVnPay;

            btnMethodCash.NormalColor = !isVnPay ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg;
            btnMethodCash.HoverColor = !isVnPay ? CafeTheme.CoffeeHover : CafeTheme.BorderNormal;
            btnMethodCash.ForeColor = !isVnPay ? Color.White : CafeTheme.TextPrimary;

            btnMethodVnPay.NormalColor = isVnPay ? CafeTheme.InfoBlue : CafeTheme.CreamBg;
            btnMethodVnPay.HoverColor = isVnPay ? Color.FromArgb(32, 86, 145) : CafeTheme.BorderNormal;
            btnMethodVnPay.ForeColor = isVnPay ? Color.White : CafeTheme.TextPrimary;

            btnMethodCash.Invalidate();
            btnMethodVnPay.Invalidate();
        }

        private async Task ApplyVoucherAsync()
        {
            if (chkSplitMode.Checked) dgvItems.EndEdit();
            decimal tamTinh = GetCurrentTamTinh();
            if (tamTinh <= 0)
            {
                MessageBox.Show("Chưa có món nào được chọn để áp dụng mã khuyến mãi.", "Thông báo",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var res = await ApiService.PostAsync<ApplyVoucherRequest, ApplyVoucherResponse>(
                "api/payment/validate-voucher",
                new ApplyVoucherRequest { MaKM = txtVoucher.Value.Trim(), TongTien = tamTinh });

            if (!res.Success || res.Data == null)
            {
                _appliedVoucher = null;
                lblVoucherStatus.Text = res.Message;
                lblVoucherStatus.ForeColor = CafeTheme.DangerRed;
                RecalcSummary();
                return;
            }

            _appliedVoucher = res.Data;
            lblVoucherStatus.Text = $"{res.Data.TenKM} (-{res.Data.PhanTramGiam}% = -{res.Data.SoTienGiam:N0} đ)";
            lblVoucherStatus.ForeColor = CafeTheme.SuccessGreen;
            RecalcSummary();
        }

        private async Task ConfirmCashCheckoutAsync()
        {
            if (_bill == null) return;

            var splitItems = GetSelectedSplitItems();
            if (chkSplitMode.Checked && splitItems.Count == 0)
            {
                MessageBox.Show("Bạn đang bật chế độ Tách món, hãy tích chọn ít nhất 1 món cần thanh toán.",
                    "Chưa chọn món tách", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            decimal due = GetCurrentPayableAmount();
            decimal cashGiven = due;
            if (!string.IsNullOrWhiteSpace(txtCashGiven.Value))
            {
                string cleanedCash = txtCashGiven.Value
                    .Replace(",", "")
                    .Replace(".", "")
                    .Replace("đ", "")
                    .Replace("d", "")
                    .Replace(" ", "")
                    .Trim();
                if (!decimal.TryParse(cleanedCash, out cashGiven))
                {
                    MessageBox.Show("Số tiền khách đưa không hợp lệ.", "Lỗi nhập liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            if (cashGiven < due)
            {
                MessageBox.Show($"Tiền khách đưa ({cashGiven:N0} đ) đang thiếu so với tổng thanh toán ({due:N0} đ).",
                    "Chưa đủ tiền", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnConfirmCash.Enabled = false;
            btnConfirmCash.Text = "Đang xử lý...";
            try
            {
                ApiResponse<CheckoutResultDto> res;
                if (chkSplitMode.Checked)
                {
                    res = await ApiService.PostAsync<SplitBillRequest, CheckoutResultDto>("api/payment/split-bill", new SplitBillRequest
                    {
                        MaBan = _maBan,
                        MaNV = AppSession.CurrentUser?.UserId,
                        MaKM = _appliedVoucher?.MaKM,
                        DiemSuDung = (int)nudPoints.Value,
                        PhuongThucTT = "TienMat",
                        TienKhachDua = cashGiven,
                        Items = splitItems
                    });
                }
                else
                {
                    res = await ApiService.PostAsync<CheckoutRequest, CheckoutResultDto>("api/payment/checkout-cash", new CheckoutRequest
                    {
                        MaBan = _maBan,
                        MaNV = AppSession.CurrentUser?.UserId,
                        MaKM = _appliedVoucher?.MaKM,
                        DiemSuDung = (int)nudPoints.Value,
                        TienKhachDua = cashGiven
                    });
                }

                HandleCheckoutFinished(res);
            }
            finally
            {
                btnConfirmCash.Enabled = true;
                btnConfirmCash.Text = "XÁC NHẬN THANH TOÁN & IN BILL";
            }
        }

        private async Task CreateVnPayQrAsync()
        {
            if (_bill == null) return;
            var splitItems = GetSelectedSplitItems();
            if (chkSplitMode.Checked && splitItems.Count == 0)
            {
                MessageBox.Show("Hãy tích chọn ít nhất 1 món cần tách trước khi tạo mã VNPAY.", "Thông báo",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnCreateQr.Enabled = false;
            btnCreateQr.Text = "Đang tạo QR...";
            try
            {
                var res = await ApiService.PostAsync<VnPayCreateRequest, VnPayCreateResponse>("api/payment/create-vnpay", new VnPayCreateRequest
                {
                    MaBan = _maBan,
                    MaNV = AppSession.CurrentUser?.UserId,
                    MaKM = _appliedVoucher?.MaKM,
                    DiemSuDung = (int)nudPoints.Value,
                    SplitItems = chkSplitMode.Checked ? splitItems : null
                });

                if (!res.Success || res.Data == null)
                {
                    MessageBox.Show(res.Message, "Không thể tạo QR VNPAY", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _currentTxnRef = res.Data.TxnRef;
                _currentPaymentUrl = res.Data.PaymentUrl;
                RenderQrCode(res.Data.QrContent);

                btnOpenSandbox.Enabled = true;
                lblVnPayStatus.Text = $"Mã GD: {res.Data.TxnRef} — Đang chờ quét QR hoặc xác nhận Demo.";
                lblVnPayStatus.ForeColor = CafeTheme.InfoBlue;
            }
            finally
            {
                btnCreateQr.Enabled = true;
                btnCreateQr.Text = "Tạo mã QR VNPAY";
            }
        }

        private void RenderQrCode(string content)
        {
            using var qrGen = new QRCodeGenerator();
            using var qrData = qrGen.CreateQrCode(content, QRCodeGenerator.ECCLevel.Q);
            using var pngQr = new PngByteQRCode(qrData);
            byte[] bytes = pngQr.GetGraphic(8);
            using var ms = new MemoryStream(bytes);
            using var temp = Image.FromStream(ms);

            _qrBitmap?.Dispose();
            _qrBitmap = new Bitmap(temp);
            picQr.Image = _qrBitmap;
        }

        private void OpenVnPayBrowser()
        {
            if (string.IsNullOrWhiteSpace(_currentPaymentUrl)) return;
            Process.Start(new ProcessStartInfo(_currentPaymentUrl) { UseShellExecute = true });
        }

        private async Task ConfirmVnPayDemoAsync()
        {
            if (_bill == null) return;
            var splitItems = GetSelectedSplitItems();
            if (chkSplitMode.Checked && splitItems.Count == 0)
            {
                MessageBox.Show("Hãy tích chọn ít nhất 1 món cần tách thanh toán.", "Thông báo",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnConfirmDemo.Enabled = false;
            btnConfirmDemo.Text = "Đang xác nhận...";
            try
            {
                var res = await ApiService.PostAsync<ConfirmVnPayDemoRequest, CheckoutResultDto>(
                    "api/payment/confirm-vnpay-demo",
                    new ConfirmVnPayDemoRequest
                    {
                        MaBan = _maBan,
                        MaNV = AppSession.CurrentUser?.UserId,
                        MaKM = _appliedVoucher?.MaKM,
                        DiemSuDung = (int)nudPoints.Value,
                        TxnRef = _currentTxnRef,
                        SplitItems = chkSplitMode.Checked ? splitItems : null
                    });

                HandleCheckoutFinished(res);
            }
            finally
            {
                btnConfirmDemo.Enabled = true;
                btnConfirmDemo.Text = "XÁC NHẬN ĐÃ CHUYỂN KHOẢN (DEMO / VIETQR)";
            }
        }

        private async void HandleCheckoutFinished(ApiResponse<CheckoutResultDto> res)
        {
            if (!res.Success || res.Data == null)
            {
                MessageBox.Show(res.Message, "Thanh toán thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            LastReceipt = res.Data;
            MessageBox.Show(res.Message, "Thanh toán thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);

            if (chkAutoPrint.Checked)
                ReceiptPrintService.ShowPrintPreview(res.Data, this);

            if (res.Data.TableReleased)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                // Tách bill xong nhưng bàn vẫn còn món chưa thanh toán -> tải lại phần còn lại
                chkSplitMode.Checked = false;
                await LoadBillAsync();
            }
        }

        private void HandlePaymentSuccessSignalR(PaymentSuccessEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (evt.MaBan != _maBan) return;

            // Chỉ tự phản hồi khi giao dịch khớp TxnRef từ trình duyệt VNPAY Sandbox callback
            if (string.IsNullOrWhiteSpace(_currentTxnRef) || evt.TxnRef != _currentTxnRef)
                return;

            BeginInvoke(async () =>
            {
                _currentTxnRef = null;
                _currentPaymentUrl = null;
                btnOpenSandbox.Enabled = false;
                lblVnPayStatus.Text = "VNPAY Callback đã xác nhận thanh toán thành công!";
                lblVnPayStatus.ForeColor = CafeTheme.SuccessGreen;

                if (evt.Receipt != null)
                    LastReceipt = evt.Receipt;

                MessageBox.Show(evt.Message, "VNPAY Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);

                if (chkAutoPrint.Checked && evt.Receipt != null)
                    ReceiptPrintService.ShowPrintPreview(evt.Receipt, this);

                if (evt.TableReleased)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    chkSplitMode.Checked = false;
                    await LoadBillAsync();
                }
            });
        }
    }
}
