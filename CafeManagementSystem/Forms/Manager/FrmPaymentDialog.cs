using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using QRCoder;
using System.Diagnostics;

namespace CafeManagementSystem.Forms.Manager
{
    public class FrmPaymentDialog : Form
    {
        private static readonly HttpClient _qrHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

        private int? _maBan;
        private readonly int? _targetOrderId;
        private bool IsSingleOrderMode => _targetOrderId.HasValue && !_maBan.HasValue;

        private Label lblHeaderSub = null!;
        private Label lblCustomerInfo = null!;
        private CheckBox chkSplitMode = null!;
        private RoundedButton btnSwitchTable = null!;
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
        private RoundedButton btnOpenVnPayUrl = null!;
        private System.Windows.Forms.Timer _pollTimer = null!;
        private bool _isCheckingStatus;
        private bool _handledExternalPayment;
        private bool _isSubmittingCashCheckout;
        private bool _checkoutCompletedLocally;

        private CheckBox chkAutoPrint = null!;
        private Label lblModalError = null!;

        private BillSummaryDto? _bill;
        private ApplyVoucherResponse? _appliedVoucher;
        private bool _isVnPayMode;
        private bool _autoCheckEnabled = true;
        private string? _currentTxnRef;
        private string? _currentPaymentUrl;
        private string? _currentBankName;
        private Bitmap? _qrBitmap;

        public CheckoutResultDto? LastReceipt { get; private set; }

        public FrmPaymentDialog(int? maBan, int? targetOrderId = null)
        {
            _maBan = maBan;
            _targetOrderId = targetOrderId;
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadBillAsync();
            SignalRService.OnPaymentSuccess += HandlePaymentSuccessSignalR;
            SignalRService.OnTableTransferred += HandleTableTransferredSignalR;
            FormClosed += (s, e) =>
            {
                SignalRService.OnPaymentSuccess -= HandlePaymentSuccessSignalR;
                SignalRService.OnTableTransferred -= HandleTableTransferredSignalR;
                _pollTimer?.Stop();
                _pollTimer?.Dispose();
                if (!string.IsNullOrWhiteSpace(_currentTxnRef))
                {
                    string txnToCancel = _currentTxnRef;
                    _currentTxnRef = null;
                    _ = PaymentHelper.CancelPendingSessionSafeAsync(txnToCancel);
                }
                if (picQr != null && !picQr.IsDisposed) picQr.Image = null;
                _qrBitmap?.Dispose();
                _qrBitmap = null;
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = IsSingleOrderMode ? $"Thanh toán đơn #{_targetOrderId} (Mang về) — The UIT Coffee" : $"Thanh toán bàn #{_maBan} — The UIT Coffee";
            ClientSize = new Size(1080, 756);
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
                AutoSize = true,
                UseMnemonic = false
            });
            lblHeaderSub = new Label
            {
                Text = IsSingleOrderMode ? $"Đang tải thông tin đơn #{_targetOrderId}..." : $"Đang tải thông tin bàn #{_maBan}...",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(24, 41),
                Size = new Size(780, 22)
            };
            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 260,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 17, 20, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnReload = new RoundedButton
            {
                Text = "Tải lại",
                Size = new Size(96, 38),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f
            };
            btnReload.Click += async (s, e) => await LoadBillAsync();

            btnSwitchTable = new RoundedButton
            {
                Text = "Chuyển bàn",
                Size = new Size(124, 38),
                Margin = new Padding(0),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Visible = !IsSingleOrderMode
            };
            btnSwitchTable.Click += async (s, e) => await SwitchTableDuringPaymentAsync();

            hdrRight.Controls.AddRange(new Control[] { btnReload, btnSwitchTable });
            header.Controls.AddRange(new Control[] { lblHeaderSub, hdrRight });

            // ================= CỘT TRÁI: CHI TIẾT BILL + VOUCHER + CRM =================
            var leftCard = new RoundedPanel
            {
                Location = new Point(18, 88),
                Size = new Size(600, 650),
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
                Cursor = Cursors.Hand,
                Visible = !IsSingleOrderMode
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
                Size = new Size(428, 650),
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
                Text = "VIETQR TỰ ĐỘNG",
                Location = new Point(220, 48),
                Size = new Size(188, 42),
                BorderRadius = 10
            };
            btnMethodVnPay.Click += async (s, e) =>
            {
                SwitchPaymentMethod(true);
                if (string.IsNullOrWhiteSpace(_currentTxnRef) && _bill != null)
                    await CreateVnPayQrAsync();
            };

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
                Location = new Point(64, 34),
                Size = new Size(260, 260),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            picQr = new PictureBox
            {
                Location = new Point(10, 10),
                Size = new Size(240, 240),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.White
            };
            qrFrame.Controls.Add(picQr);

            lblVnPayStatus = new Label
            {
                Text = "Đang chuẩn bị mã VietQR tự động xác nhận qua SePay...",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.InfoBlue,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(0, 302),
                Size = new Size(388, 66)
            };

            btnCreateQr = new RoundedButton
            {
                Text = "Tạo lại mã QR thanh toán",
                Location = new Point(0, 382),
                Size = new Size(388, 46),
                BorderRadius = 10,
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Font = CafeTheme.FontBodyBold(9.8f)
            };
            btnCreateQr.Click += async (s, e) => await CreateVnPayQrAsync();

            btnOpenVnPayUrl = new RoundedButton
            {
                Text = "Mở cổng VNPAY",
                Location = new Point(242, 382),
                Size = new Size(146, 46),
                BorderRadius = 10,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9.5f),
                Visible = false
            };
            btnOpenVnPayUrl.Click += (s, e) =>
            {
                if (!PaymentHelper.TryOpenPaymentUrl(_currentPaymentUrl, out string? err) && !string.IsNullOrEmpty(err))
                    ShowModalError("Không thể mở cổng VNPAY", err);
            };

            pnlVnPay.Controls.AddRange(new Control[]
            {
                lblVnPayAmount, qrFrame, lblVnPayStatus, btnCreateQr, btnOpenVnPayUrl
            });

            _pollTimer = new System.Windows.Forms.Timer { Interval = 2800 };
            _pollTimer.Tick += async (s, e) => await PollSePayStatusAsync();

            lblModalError = new Label
            {
                Location = new Point(20, 556),
                Size = new Size(388, 38),
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.DangerRed,
                BackColor = Color.FromArgb(254, 242, 242),
                Padding = new Padding(8, 4, 8, 4),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false,
                Visible = false
            };

            chkAutoPrint = new CheckBox
            {
                Text = "Tự động mở xem trước in hóa đơn 80mm sau khi thanh toán",
                Checked = true,
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(20, 602),
                Size = new Size(388, 28)
            };

            rightCard.Controls.AddRange(new Control[] { btnMethodCash, btnMethodVnPay, pnlCash, pnlVnPay, lblModalError, chkAutoPrint });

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

        private void ShowModalError(string title, string message)
        {
            if (lblModalError != null && !lblModalError.IsDisposed)
            {
                lblModalError.Text = $"{title}: {message}";
                lblModalError.Visible = true;
                lblModalError.BringToFront();
            }
            NotificationService.Push(title, message, NotificationKind.Warning, "tables");
        }

        private async Task LoadBillAsync()
        {
            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

            string url = _targetOrderId.HasValue
                ? $"api/payment/bill-by-order/{_targetOrderId.Value}"
                : $"api/payment/bill-by-table/{_maBan}";
            var res = await ApiService.GetAsync<BillSummaryDto>(url);
            if (IsDisposed || !IsHandleCreated) return;

            if (!res.Success || res.Data == null)
            {
                NotificationService.Push("Không thể mở hóa đơn", res.Message, NotificationKind.Warning, "tables");
                MessageBox.Show(this, res.Message, "Không thể mở hóa đơn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (IsHandleCreated && !IsDisposed) BeginInvoke(Close);
                return;
            }

            _bill = res.Data;
            _appliedVoucher = null;
            _currentTxnRef = null;
            _currentPaymentUrl = null;
            _pollTimer.Stop();
            picQr.Image = null;
            _qrBitmap?.Dispose();
            _qrBitmap = null;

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

            // Nếu số tiền thay đổi sau khi đã tạo QR -> hủy QR cũ tránh lệch số tiền
            if (!string.IsNullOrWhiteSpace(_currentTxnRef))
            {
                string oldTxnRef = _currentTxnRef;
                _currentTxnRef = null;
                _currentPaymentUrl = null;
                _pollTimer.Stop();
                picQr.Image = null;
                _qrBitmap?.Dispose();
                _qrBitmap = null;
                btnOpenVnPayUrl.Visible = false;
                btnCreateQr.Size = new Size(388, 46);
                lblVnPayStatus.Text = "Số tiền vừa thay đổi — bấm 'Tạo lại mã QR thanh toán' để cập nhật mã mới.";
                lblVnPayStatus.ForeColor = CafeTheme.WarningAmber;
                _ = PaymentHelper.CancelPendingSessionSafeAsync(oldTxnRef);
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
            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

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
                lblVoucherStatus.Text = "Chưa có món nào được chọn để áp dụng mã khuyến mãi.";
                lblVoucherStatus.ForeColor = CafeTheme.DangerRed;
                return;
            }

            var res = await ApiService.PostAsync<ApplyVoucherRequest, ApplyVoucherResponse>(
                "api/payment/validate-voucher",
                new ApplyVoucherRequest { MaKM = txtVoucher.Value.Trim(), TongTien = tamTinh });
            if (IsDisposed || !IsHandleCreated) return;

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
            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

            var splitItems = GetSelectedSplitItems();
            if (chkSplitMode.Checked && splitItems.Count == 0)
            {
                ShowModalError("Chưa chọn món tách", "Bạn đang bật chế độ Tách món, hãy tích chọn ít nhất 1 món cần thanh toán.");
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
                    lblChangeAmount.Text = "Số tiền không hợp lệ";
                    lblChangeAmount.ForeColor = CafeTheme.DangerRed;
                    return;
                }
            }

            if (cashGiven < due)
            {
                lblChangeAmount.Text = $"Thiếu {due - cashGiven:N0} đ";
                lblChangeAmount.ForeColor = CafeTheme.DangerRed;
                return;
            }

            _isSubmittingCashCheckout = true;
            btnConfirmCash.Enabled = false;
            btnConfirmCash.Text = "Đang xử lý...";
            try
            {
                ApiResponse<CheckoutResultDto> res;
                if (chkSplitMode.Checked && _maBan.HasValue)
                {
                    res = await ApiService.PostAsync<SplitBillRequest, CheckoutResultDto>("api/payment/split-bill", new SplitBillRequest
                    {
                        MaBan = _maBan.Value,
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
                        MaBan = IsSingleOrderMode ? null : _maBan,
                        MaHD = _targetOrderId,
                        MaNV = AppSession.CurrentUser?.UserId,
                        MaKM = _appliedVoucher?.MaKM,
                        DiemSuDung = (int)nudPoints.Value,
                        TienKhachDua = cashGiven
                    });
                }

                if (IsDisposed || !IsHandleCreated) return;
                await HandleCheckoutFinishedAsync(res);
            }
            finally
            {
                _isSubmittingCashCheckout = false;
                if (!IsDisposed && !btnConfirmCash.IsDisposed)
                {
                    btnConfirmCash.Enabled = true;
                    btnConfirmCash.Text = "XÁC NHẬN THANH TOÁN & IN BILL";
                }
            }
        }

        private async Task CreateVnPayQrAsync()
        {
            if (_bill == null) return;
            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

            var splitItems = GetSelectedSplitItems();
            if (chkSplitMode.Checked && splitItems.Count == 0)
            {
                lblVnPayStatus.Text = "Hãy tích chọn ít nhất 1 món cần tách trước khi tạo mã VietQR.";
                lblVnPayStatus.ForeColor = CafeTheme.DangerRed;
                return;
            }

            btnCreateQr.Enabled = false;
            btnCreateQr.Text = "Đang tạo mã VietQR...";
            try
            {
                if (!string.IsNullOrWhiteSpace(_currentTxnRef))
                {
                    _ = PaymentHelper.CancelPendingSessionSafeAsync(_currentTxnRef);
                    _currentTxnRef = null;
                    _currentPaymentUrl = null;
                }

                var res = await ApiService.PostAsync<VnPayCreateRequest, VnPayCreateResponse>("api/payment/create-vietqr", new VnPayCreateRequest
                {
                    MaBan = IsSingleOrderMode ? null : _maBan,
                    MaHD = _targetOrderId,
                    MaNV = AppSession.CurrentUser?.UserId,
                    MaKM = _appliedVoucher?.MaKM,
                    DiemSuDung = (int)nudPoints.Value,
                    SplitItems = chkSplitMode.Checked ? splitItems : null
                });

                if (IsDisposed || !IsHandleCreated) return;

                if (!res.Success || res.Data == null)
                {
                    lblVnPayStatus.Text = res.Message;
                    lblVnPayStatus.ForeColor = CafeTheme.DangerRed;
                    ShowModalError("Không thể tạo mã VietQR", res.Message);
                    return;
                }

                _currentTxnRef = res.Data.TxnRef;
                _currentPaymentUrl = res.Data.PaymentUrl;
                _currentBankName = res.Data.BankName;
                _autoCheckEnabled = res.Data.AutoCheckEnabled;
                await LoadQrImageOrFallbackAsync(res.Data.QrImageUrl, res.Data.QrContent);
                if (IsDisposed || !IsHandleCreated) return;

                bool canOpenUrl = !_autoCheckEnabled && !string.IsNullOrWhiteSpace(_currentPaymentUrl);
                btnOpenVnPayUrl.Visible = canOpenUrl;
                btnCreateQr.Size = new Size(canOpenUrl ? 234 : 388, 46);

                if (_autoCheckEnabled)
                {
                    lblVnPayStatus.Text =
                        $"{res.Data.BankName} • STK: {res.Data.AccountNumber} ({res.Data.AccountName})\n" +
                        $"Nội dung CK: {res.Data.TxnRef}\n" +
                        "● Đang tự động kiểm tra giao dịch SePay...";
                }
                else
                {
                    lblVnPayStatus.Text =
                        $"Cổng thanh toán VNPAY Sandbox\n" +
                        $"Mã tham chiếu: {res.Data.TxnRef}\n" +
                        "● Quét QR hoặc bấm 'Mở cổng VNPAY' — tự động xác nhận khi hoàn tất.";
                }
                lblVnPayStatus.ForeColor = CafeTheme.InfoBlue;

                _pollTimer.Start();
            }
            finally
            {
                if (!btnCreateQr.IsDisposed)
                {
                    btnCreateQr.Enabled = true;
                    btnCreateQr.Text = _autoCheckEnabled
                        ? (!string.IsNullOrWhiteSpace(_currentBankName) ? $"Tạo lại mã VietQR ({_currentBankName})" : "Tạo lại mã VietQR")
                        : "Tạo lại QR VNPAY";
                }
            }
        }

        private async Task LoadQrImageOrFallbackAsync(string? qrImageUrl, string fallbackContent)
        {
            Bitmap? bmp = null;
            if (!string.IsNullOrWhiteSpace(qrImageUrl))
            {
                try
                {
                    byte[] bytes = await _qrHttp.GetByteArrayAsync(qrImageUrl);
                    using var ms = new MemoryStream(bytes);
                    using var temp = Image.FromStream(ms);
                    bmp = new Bitmap(temp);
                }
                catch { bmp = null; }
            }

            if (bmp == null && !string.IsNullOrWhiteSpace(fallbackContent))
            {
                using var qrGen = new QRCodeGenerator();
                using var qrData = qrGen.CreateQrCode(fallbackContent, QRCodeGenerator.ECCLevel.Q);
                using var pngQr = new PngByteQRCode(qrData);
                byte[] bytes = pngQr.GetGraphic(8);
                using var ms = new MemoryStream(bytes);
                using var temp = Image.FromStream(ms);
                bmp = new Bitmap(temp);
            }

            if (IsDisposed || !IsHandleCreated)
            {
                bmp?.Dispose();
                return;
            }

            picQr.Image = null;
            _qrBitmap?.Dispose();
            _qrBitmap = bmp;
            picQr.Image = _qrBitmap;
        }

        private async Task PollSePayStatusAsync()
        {
            if (_isCheckingStatus || string.IsNullOrWhiteSpace(_currentTxnRef)) return;
            _isCheckingStatus = true;
            try
            {
                var res = await ApiService.GetAsync<PaymentStatusCheckDto>($"api/payment/check-status/{Uri.EscapeDataString(_currentTxnRef)}");
                if (IsDisposed || !IsHandleCreated) return;
                if (res.Success && res.Data != null)
                {
                    if (res.Data.IsPaid && res.Data.Receipt != null)
                    {
                        await CompleteAutoPaymentAsync(res.Data.Receipt, res.Data.StatusMessage);
                    }
                    else if (res.Data.IsFailed)
                    {
                        _pollTimer.Stop();
                        _currentTxnRef = null;
                        _currentPaymentUrl = null;
                        lblVnPayStatus.Text = $"✕ {res.Data.StatusMessage}\nVui lòng tải lại hóa đơn và tạo lại mã QR mới.";
                        lblVnPayStatus.ForeColor = CafeTheme.DangerRed;
                        ShowModalError("Đối soát QR gặp lỗi", res.Data.StatusMessage);
                    }
                }
            }
            finally
            {
                _isCheckingStatus = false;
            }
        }

        private async Task CompleteAutoPaymentAsync(CheckoutResultDto receipt, string message)
        {
            if (string.IsNullOrWhiteSpace(_currentTxnRef)) return;
            _currentTxnRef = null;
            _currentPaymentUrl = null;
            _pollTimer.Stop();
            btnOpenVnPayUrl.Visible = false;
            btnCreateQr.Size = new Size(388, 46);

            try
            {
                lblVnPayStatus.Text = "✓ Đã tự động nhận tiền thanh toán thành công!";
                lblVnPayStatus.ForeColor = CafeTheme.SuccessGreen;
                LastReceipt = receipt;

                NotificationService.Push("Thanh toán QR thành công", message, NotificationKind.Success, "tables");

                if (chkAutoPrint.Checked)
                    ReceiptPrintService.ShowPrintPreview(receipt, this);

                if (receipt.TableReleased || IsSingleOrderMode)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    chkSplitMode.Checked = false;
                    await LoadBillAsync();
                }
            }
            catch (Exception ex)
            {
                ShowModalError("Cảnh báo thanh toán", $"Lỗi hoàn tất thanh toán: {ex.Message}");
            }
        }

        private async Task HandleCheckoutFinishedAsync(ApiResponse<CheckoutResultDto> res)
        {
            if (!res.Success || res.Data == null)
            {
                ShowModalError("Thanh toán thất bại", res.Message);
                return;
            }

            try
            {
                _checkoutCompletedLocally = true;
                LastReceipt = res.Data;
                NotificationService.Push("Thanh toán thành công", res.Message, NotificationKind.Success, "tables");

                if (chkAutoPrint.Checked)
                    ReceiptPrintService.ShowPrintPreview(res.Data, this);

                if (res.Data.TableReleased || IsSingleOrderMode)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    // Tách bill xong nhưng bàn vẫn còn món chưa thanh toán -> tải lại phần còn lại
                    _checkoutCompletedLocally = false;
                    chkSplitMode.Checked = false;
                    await LoadBillAsync();
                }
            }
            catch (Exception ex)
            {
                ShowModalError("Cảnh báo thanh toán", $"Lỗi hoàn tất thanh toán: {ex.Message}");
            }
        }

        private async Task SwitchTableDuringPaymentAsync()
        {
            if (!_maBan.HasValue) return;
            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

            var tablesRes = await ApiService.GetAsync<List<TableDto>>("api/tables");
            if (IsDisposed || !IsHandleCreated) return;
            if (!tablesRes.Success || tablesRes.Data == null)
            {
                ShowModalError("Không tải được danh sách bàn", tablesRes.Message);
                return;
            }

            var emptyTables = tablesRes.Data
                .Where(t => t.MaBan != _maBan.Value && t.TrangThai == CafeShared.Constants.TableStatus.Trong)
                .ToList();

            if (emptyTables.Count == 0)
            {
                ShowModalError("Hết bàn trống", "Hiện không còn bàn Trống nào để chuyển sang!");
                return;
            }

            using var picker = new Form
            {
                Text = "Chuyển bàn trong lúc thanh toán",
                ClientSize = new Size(380, 220),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = CafeTheme.CreamBg,
                Font = CafeTheme.FontBody(10f)
            };
            var lbl = new Label
            {
                Text = $"Chọn bàn trống để chuyển từ {_bill?.TenBan ?? $"Bàn #{_maBan}"} sang:",
                Location = new Point(20, 20),
                Size = new Size(340, 42),
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary
            };
            var cbo = new ComboBox
            {
                Location = new Point(20, 72),
                Size = new Size(340, 34),
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = emptyTables,
                DisplayMember = nameof(TableDto.TenBan),
                ValueMember = nameof(TableDto.MaBan)
            };
            var btnOk = new RoundedButton
            {
                Text = "Xác nhận chuyển bàn",
                Location = new Point(20, 140),
                Size = new Size(200, 42),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145)
            };
            btnOk.Click += (s, e) => { picker.DialogResult = DialogResult.OK; picker.Close(); };

            var btnCancel = new RoundedButton
            {
                Text = "Hủy",
                Location = new Point(232, 140),
                Size = new Size(128, 42),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnCancel.Click += (s, e) => picker.Close();

            picker.Controls.AddRange(new Control[] { lbl, cbo, btnOk, btnCancel });
            if (picker.ShowDialog(this) != DialogResult.OK || cbo.SelectedItem is not TableDto target) return;

            var trRes = await ApiService.PostAsync<TransferTableRequest, string>("api/tables/transfer", new TransferTableRequest
            {
                FromMaBan = _maBan.Value,
                ToMaBan = target.MaBan
            });
            if (IsDisposed || !IsHandleCreated) return;

            if (!trRes.Success)
            {
                ShowModalError("Không thể chuyển bàn", trRes.Message);
                return;
            }

            _maBan = target.MaBan;
            if (_bill != null)
            {
                _bill.MaBan = target.MaBan;
                _bill.TenBan = target.TenBan;
            }
            Text = $"Thanh toán {target.TenBan} — The UIT Coffee";
            lblHeaderSub.Text = $"{target.TenBan}  •  Gồm {string.Join(", ", (_bill?.OrderIds ?? new List<int>()).Select(x => $"Đơn #{x}"))}";
            NotificationService.Push("Chuyển bàn thành công", trRes.Message, NotificationKind.Success, "tables");
        }

        private void HandleTableTransferredSignalR(TableTransferredEvent evt)
        {
            if (!IsHandleCreated || IsDisposed || !_maBan.HasValue || evt.FromMaBan != _maBan.Value) return;
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                _maBan = evt.ToMaBan;
                if (_bill != null)
                {
                    _bill.MaBan = evt.ToMaBan;
                    _bill.TenBan = evt.ToTenBan;
                }
                Text = $"Thanh toán {evt.ToTenBan} — The UIT Coffee";
                lblHeaderSub.Text = $"{evt.ToTenBan}  •  Gồm {string.Join(", ", (_bill?.OrderIds ?? new List<int>()).Select(x => $"Đơn #{x}"))}";
            });
        }

        private void HandlePaymentSuccessSignalR(PaymentSuccessEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            bool match = IsSingleOrderMode
                ? (_targetOrderId.HasValue && evt.PaidOrderIds.Contains(_targetOrderId.Value))
                : (_maBan.HasValue && evt.MaBan == _maBan.Value);
            if (!match) return;

            BeginInvoke(async () =>
            {
                if (IsDisposed || !IsHandleCreated) return;

                if (!string.IsNullOrWhiteSpace(_currentTxnRef) && evt.TxnRef == _currentTxnRef && evt.Receipt != null)
                {
                    await CompleteAutoPaymentAsync(evt.Receipt, evt.Message);
                    return;
                }

                if (_isSubmittingCashCheckout || _checkoutCompletedLocally || _handledExternalPayment || DialogResult == DialogResult.OK)
                    return;

                _pollTimer.Stop();
                _currentTxnRef = null;
                _currentPaymentUrl = null;

                if (evt.Receipt != null)
                    LastReceipt = evt.Receipt;

                if (evt.Receipt?.TableReleased == true || evt.TableReleased || IsSingleOrderMode)
                {
                    _handledExternalPayment = true;
                    NotificationService.Push(
                        "Bàn đã thanh toán",
                        string.IsNullOrWhiteSpace(evt.Message)
                            ? "Bàn này đã được thanh toán hoàn tất."
                            : evt.Message,
                        NotificationKind.Success,
                        "tables");
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    NotificationService.Push(
                        "Hóa đơn đã cập nhật",
                        "Một phần hóa đơn của bàn vừa được thanh toán. Danh sách món đã được tải lại.",
                        NotificationKind.Info,
                        "tables");
                    chkSplitMode.Checked = false;
                    await LoadBillAsync();
                }
            });
        }
    }
}
