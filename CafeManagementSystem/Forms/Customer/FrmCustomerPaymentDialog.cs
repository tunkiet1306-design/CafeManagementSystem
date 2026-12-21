using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using QRCoder;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmCustomerPaymentDialog : Form
    {
        private static readonly HttpClient _qrHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

        private int? _maBan;
        private readonly int? _targetOrderId;
        private string _tenBan;
        private bool IsTakeaway => _targetOrderId.HasValue && !_maBan.HasValue;

        private Label lblHeaderTitle = null!;
        private Label lblSub = null!;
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
        private Label lblTotal = null!;

        private PictureBox picQr = null!;
        private Label lblBankInfo = null!;
        private Label lblTransferCode = null!;
        private PillBadge badgeAutoStatus = null!;
        private Label lblModalError = null!;
        private RoundedButton btnCash = null!;
        private RoundedButton btnRefreshQr = null!;
        private RoundedButton btnOpenVnPay = null!;
        private Panel pnlOpenVnPaySpacer = null!;

        // Màn hình thành công tự động hiện khi nhận tiền xong
        private Panel pnlMainContent = null!;
        private RoundedPanel pnlSuccessOverlay = null!;
        private Label lblSuccessDetails = null!;

        private BillSummaryDto? _bill;
        private ApplyVoucherResponse? _appliedVoucher;
        private bool _suppressPointChange;
        private System.Windows.Forms.Timer _pointsQrDebounce = null!;
        private string? _txnRef;
        private string? _paymentUrl;
        private bool _autoCheckEnabled;
        private Bitmap? _qrBitmap;
        private System.Windows.Forms.Timer _pollTimer = null!;
        private System.Windows.Forms.Timer _elapsedTimer = null!;
        private DateTime _qrCreatedAt;
        private bool _isCheckingStatus;
        private bool _paymentCompleted;

        public bool PaidSuccessfully { get; private set; }

        public FrmCustomerPaymentDialog(int? maBan, string tenBan, int? targetOrderId = null)
        {
            _maBan = maBan;
            _tenBan = tenBan;
            _targetOrderId = targetOrderId;
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadBillAndAutoCreateQrAsync();
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
            SignalRService.OnTableTransferred += HandleTableTransferred;
            SignalRService.OnTableSessionEnded += HandleTableSessionEnded;
            FormClosed += (s, e) =>
            {
                SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
                SignalRService.OnTableTransferred -= HandleTableTransferred;
                SignalRService.OnTableSessionEnded -= HandleTableSessionEnded;
                _pollTimer?.Stop();
                _pollTimer?.Dispose();
                _elapsedTimer?.Stop();
                _elapsedTimer?.Dispose();
                _pointsQrDebounce?.Stop();
                _pointsQrDebounce?.Dispose();
                if (!_paymentCompleted && !string.IsNullOrWhiteSpace(_txnRef))
                {
                    string txnToCancel = _txnRef;
                    _txnRef = null;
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

            Text = IsTakeaway ? $"Thanh toán đơn Mang về — {_tenBan}" : $"Thanh toán tại bàn — {_tenBan}";
            ClientSize = new Size(1000, 690);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = CafeTheme.EspressoDark };
            lblHeaderTitle = new Label
            {
                Text = IsTakeaway ? $"THANH TOÁN ĐƠN MANG VỀ — #{_targetOrderId}" : $"THANH TOÁN TẠI BÀN — {_tenBan.ToUpper()}",
                Font = CafeTheme.FontHeading(14f),
                ForeColor = Color.White,
                Location = new Point(22, 10),
                AutoSize = true
            };
            header.Controls.Add(lblHeaderTitle);
            lblSub = new Label
            {
                Text = "Quét mã VietQR bằng App Ngân hàng — Có thể áp dụng Voucher & đổi điểm tích lũy trước khi quét!",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 39),
                Size = new Size(940, 20)
            };
            header.Controls.Add(lblSub);

            pnlMainContent = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            var splitGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            splitGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            splitGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));

            // LEFT: Bảng món đã gọi + Ưu đãi Voucher & Điểm tích lũy CRM
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(16, 14, 16, 14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var lblBillTitle = new Label
            {
                Text = IsTakeaway ? "CHI TIẾT ĐƠN HÀNG MANG VỀ" : "CHI TIẾT HÓA ĐƠN CỦA BÀN",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.EspressoDark,
                Dock = DockStyle.Top,
                Height = 28
            };

            var pnlDiscountAndTotal = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 266,
                Padding = new Padding(0, 8, 0, 0),
                BackColor = Color.Transparent
            };

            var lblVoucherCap = new Label
            {
                Text = "Mã khuyến mãi (Voucher)",
                Font = CafeTheme.FontBodyBold(8.8f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 6),
                AutoSize = true
            };
            txtVoucher = new ModernTextBox
            {
                Location = new Point(0, 26),
                Size = new Size(276, 36),
                Placeholder = "Nhập mã VD: WELCOME10, VIP20..."
            };
            btnApplyVoucher = new RoundedButton
            {
                Text = "Áp dụng",
                Location = new Point(284, 26),
                Size = new Size(92, 36),
                BorderRadius = 8,
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btnApplyVoucher.Click += async (s, e) => await ApplyVoucherAsync();

            btnClearVoucher = new RoundedButton
            {
                Text = "Bỏ mã",
                Location = new Point(382, 26),
                Size = new Size(76, 36),
                BorderRadius = 8,
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btnClearVoucher.Click += async (s, e) =>
            {
                _appliedVoucher = null;
                txtVoucher.ClearValue();
                lblVoucherStatus.Text = "Chưa áp dụng mã khuyến mãi.";
                lblVoucherStatus.ForeColor = CafeTheme.TextSecondary;
                RecalcTotals();
                await CreateQrAsync();
            };

            lblVoucherStatus = new Label
            {
                Text = "Chưa áp dụng mã khuyến mãi.",
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(0, 65),
                Size = new Size(462, 18),
                AutoEllipsis = true
            };

            var lblPointsCap = new Label
            {
                Text = "Đổi điểm tích lũy thành viên (1 điểm = 1.000 đ)",
                Font = CafeTheme.FontBodyBold(8.8f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 88),
                AutoSize = true
            };
            nudPoints = new NumericUpDown
            {
                Location = new Point(0, 110),
                Size = new Size(106, 30),
                Minimum = 0,
                Maximum = 0,
                Enabled = false,
                Font = CafeTheme.FontBodyBold(9.8f)
            };
            nudPoints.ValueChanged += (s, e) =>
            {
                if (_suppressPointChange) return;
                RecalcTotals();
                if (!_paymentCompleted)
                {
                    _pointsQrDebounce.Stop();
                    _pointsQrDebounce.Start();
                }
            };

            btnMaxPoints = new RoundedButton
            {
                Text = "Dùng tối đa",
                Location = new Point(114, 108),
                Size = new Size(102, 32),
                BorderRadius = 8,
                NormalColor = CafeTheme.CaramelAccent,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(8.4f),
                Enabled = false
            };
            btnMaxPoints.Click += async (s, e) =>
            {
                ApplyMaxPoints();
                _pointsQrDebounce.Stop();
                await CreateQrAsync();
            };

            lblPointHint = new Label
            {
                Text = "Hiện có 0 điểm",
                Font = CafeTheme.FontSmall(8.3f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(224, 114),
                Size = new Size(238, 22),
                AutoEllipsis = true
            };

            var sumBox = new RoundedPanel
            {
                Location = new Point(0, 148),
                Size = new Size(462, 112),
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal
            };

            lblTamTinh = CreateSummaryRow(sumBox, "Tạm tính:", "0 đ", 10, CafeTheme.FontBody(9.2f), CafeTheme.TextPrimary);
            lblGiamVoucher = CreateSummaryRow(sumBox, "Giảm Voucher:", "-0 đ", 33, CafeTheme.FontBody(9.2f), CafeTheme.SuccessGreen);
            lblGiamDiem = CreateSummaryRow(sumBox, "Giảm điểm CRM:", "-0 đ", 56, CafeTheme.FontBody(9.2f), CafeTheme.SuccessGreen);

            var sumDivider = new Panel { Location = new Point(12, 78), Size = new Size(438, 1), BackColor = CafeTheme.BorderNormal };
            sumBox.Controls.Add(sumDivider);

            lblTotal = CreateSummaryRow(sumBox, "TỔNG THANH TOÁN:", "0 đ", 83, CafeTheme.FontHeading(12.2f), CafeTheme.DangerRed);

            pnlDiscountAndTotal.Controls.AddRange(new Control[]
            {
                lblVoucherCap, txtVoucher, btnApplyVoucher, btnClearVoucher, lblVoucherStatus,
                lblPointsCap, nudPoints, btnMaxPoints, lblPointHint, sumBox
            });

            dgvItems = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = CafeTheme.SoftInputBg,
                BorderStyle = BorderStyle.FixedSingle,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                EnableHeadersVisualStyles = false,
                Font = CafeTheme.FontSmall(9f)
            };
            dgvItems.ColumnHeadersDefaultCellStyle.BackColor = CafeTheme.EspressoDark;
            dgvItems.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            dgvItems.ColumnHeadersDefaultCellStyle.Font = CafeTheme.FontBodyBold(9f);
            dgvItems.ColumnHeadersHeight = 32;
            dgvItems.RowTemplate.Height = 32;

            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "Mon", HeaderText = "Món & Tùy chọn", FillWeight = 58 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "SL", HeaderText = "SL", FillWeight = 12 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "TT", HeaderText = "Thành tiền", FillWeight = 30 });

            leftCard.Controls.Add(dgvItems);
            leftCard.Controls.Add(pnlDiscountAndTotal);
            leftCard.Controls.Add(lblBillTitle);

            // RIGHT: 2 phương thức thanh toán (Tiền mặt + VietQR tự động xác nhận)
            var rightCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var topCashPanel = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Color.Transparent };
            topCashPanel.Controls.Add(new Label
            {
                Text = "CÁCH 1: TIỀN MẶT TẠI BÀN / QUẦY",
                Font = CafeTheme.FontSubHeading(9.5f),
                ForeColor = CafeTheme.SuccessGreen,
                Dock = DockStyle.Top,
                Height = 24
            });
            btnCash = new RoundedButton
            {
                Text = "GỌI NHÂN VIÊN THU TIỀN MẶT",
                Dock = DockStyle.Top,
                Height = 42,
                Margin = new Padding(0, 4, 0, 8),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9.5f)
            };
            btnCash.Click += async (s, e) => await RequestCashPaymentAsync();
            topCashPanel.Controls.Add(btnCash);
            btnCash.BringToFront();

            var divider = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = CafeTheme.BorderNormal };

            var qrSection = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = Color.Transparent };

            var qrHeaderRow = new Panel { Dock = DockStyle.Top, Height = 28, BackColor = Color.Transparent };
            qrHeaderRow.Controls.Add(new Label
            {
                Text = "CÁCH 2: THANH TOÁN QR (TỰ ĐỘNG)",
                Font = CafeTheme.FontSubHeading(9.5f),
                ForeColor = CafeTheme.InfoBlue,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            });
            btnOpenVnPay = new RoundedButton
            {
                Text = "Mở VNPAY",
                Dock = DockStyle.Right,
                Width = 88,
                BorderRadius = 7,
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                ForeColor = Color.White,
                Font = CafeTheme.FontSmall(8.2f),
                Visible = false
            };
            btnOpenVnPay.Click += (s, e) =>
            {
                if (!PaymentHelper.TryOpenPaymentUrl(_paymentUrl, out string? err) && !string.IsNullOrEmpty(err))
                    ShowModalError("Không thể mở cổng VNPAY", err);
            };
            pnlOpenVnPaySpacer = new Panel { Dock = DockStyle.Right, Width = 6, BackColor = Color.Transparent, Visible = false };
            btnRefreshQr = new RoundedButton
            {
                Text = "Tạo lại QR",
                Dock = DockStyle.Right,
                Width = 88,
                BorderRadius = 7,
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.BorderNormal,
                ForeColor = CafeTheme.EspressoDark,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Font = CafeTheme.FontSmall(8.2f)
            };
            btnRefreshQr.Click += async (s, e) => await CreateQrAsync();
            qrHeaderRow.Controls.Add(btnOpenVnPay);
            qrHeaderRow.Controls.Add(pnlOpenVnPaySpacer);
            qrHeaderRow.Controls.Add(btnRefreshQr);

            var qrBottomInfo = new Panel { Dock = DockStyle.Bottom, Height = 104, BackColor = Color.Transparent };

            lblBankInfo = new Label
            {
                Text = "Đang tải thông tin ngân hàng thụ hưởng...",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.EspressoDark,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 26
            };

            lblTransferCode = new Label
            {
                Text = "Nội dung CK: ...",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CoffeePrimary,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 24
            };

            var statusWrap = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 6, 0, 0), BackColor = Color.Transparent };
            badgeAutoStatus = new PillBadge
            {
                Text = "● Đang khởi tạo mã VietQR...",
                Dock = DockStyle.Fill,
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            badgeAutoStatus.ApplyTone(CafeTheme.SemanticTone.Info);
            statusWrap.Controls.Add(badgeAutoStatus);

            qrBottomInfo.Controls.Add(statusWrap);
            qrBottomInfo.Controls.Add(lblTransferCode);
            qrBottomInfo.Controls.Add(lblBankInfo);

            var qrCenterWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 6), BackColor = Color.Transparent };
            picQr = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.White
            };
            qrCenterWrap.Controls.Add(picQr);

            qrSection.Controls.Add(qrCenterWrap);
            qrSection.Controls.Add(qrBottomInfo);
            qrSection.Controls.Add(qrHeaderRow);

            lblModalError = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 38,
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.DangerRed,
                BackColor = Color.FromArgb(254, 242, 242),
                Padding = new Padding(8, 4, 8, 4),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false,
                Visible = false
            };

            rightCard.Controls.Add(qrSection);
            rightCard.Controls.Add(lblModalError);
            rightCard.Controls.Add(divider);
            rightCard.Controls.Add(topCashPanel);
            qrSection.BringToFront();

            splitGrid.Controls.Add(leftCard, 0, 0);
            splitGrid.Controls.Add(rightCard, 1, 0);
            pnlMainContent.Controls.Add(splitGrid);

            // Overlay màn hình Thanh toán thành công (tự hiện khi tiền vào tài khoản!)
            pnlSuccessOverlay = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(36),
                BorderRadius = 16,
                FillColor = Color.White,
                BorderColor = CafeTheme.SuccessGreen,
                BorderThickness = 2f,
                TopAccentColor = CafeTheme.SuccessGreen,
                TopAccentHeight = 10,
                Visible = false
            };

            var lblCheckIcon = new Label
            {
                Text = "✓",
                Font = new Font("Segoe UI", 54f, FontStyle.Bold),
                ForeColor = CafeTheme.SuccessGreen,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 106
            };
            var lblOkTitle = new Label
            {
                Text = "THANH TOÁN CHUYỂN KHOẢN THÀNH CÔNG!",
                Font = CafeTheme.FontHeading(17f),
                ForeColor = CafeTheme.SuccessGreen,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 42
            };
            lblSuccessDetails = new Label
            {
                Text = "",
                Font = CafeTheme.FontBody(11f),
                ForeColor = CafeTheme.TextPrimary,
                TextAlign = ContentAlignment.TopCenter,
                Dock = DockStyle.Fill,
                Padding = new Padding(20, 14, 20, 14)
            };
            var btnFinish = new RoundedButton
            {
                Text = "HOÀN TẤT & QUAY VỀ MÀN HÌNH CHÍNH",
                Dock = DockStyle.Bottom,
                Height = 50,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold)
            };
            btnFinish.Click += (s, e) =>
            {
                DialogResult = DialogResult.OK;
                Close();
            };

            pnlSuccessOverlay.Controls.Add(lblSuccessDetails);
            pnlSuccessOverlay.Controls.Add(lblOkTitle);
            pnlSuccessOverlay.Controls.Add(lblCheckIcon);
            pnlSuccessOverlay.Controls.Add(btnFinish);
            pnlMainContent.Controls.Add(pnlSuccessOverlay);
            pnlSuccessOverlay.BringToFront();

            Controls.Add(pnlMainContent);
            Controls.Add(header);

            _pollTimer = new System.Windows.Forms.Timer { Interval = 2800 };
            _pollTimer.Tick += async (s, e) => await CheckPaymentStatusBackupAsync();

            _elapsedTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _elapsedTimer.Tick += (s, e) =>
            {
                if (_paymentCompleted || string.IsNullOrEmpty(_txnRef)) return;
                var sec = Math.Max(0, (int)(DateTime.Now - _qrCreatedAt).TotalSeconds);
                string statusPrefix = _autoCheckEnabled
                    ? "● Đang tự động kiểm tra giao dịch..."
                    : "● Đang chờ xác nhận từ cổng VNPAY...";
                badgeAutoStatus.Text = $"{statusPrefix} ({sec / 60:00}:{sec % 60:00})";
                badgeAutoStatus.Invalidate();
            };

            _pointsQrDebounce = new System.Windows.Forms.Timer { Interval = 450 };
            _pointsQrDebounce.Tick += async (s, e) =>
            {
                _pointsQrDebounce.Stop();
                if (!IsDisposed && IsHandleCreated && !_paymentCompleted)
                    await CreateQrAsync();
            };

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private static Label CreateSummaryRow(Panel container, string title, string initialVal, int y, Font font, Color valColor)
        {
            container.Controls.Add(new Label
            {
                Text = title,
                Font = font,
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(12, y),
                AutoSize = true
            });
            var lblVal = new Label
            {
                Text = initialVal,
                Font = font,
                ForeColor = valColor,
                Location = new Point(190, y),
                Size = new Size(260, 22),
                TextAlign = ContentAlignment.MiddleRight
            };
            container.Controls.Add(lblVal);
            return lblVal;
        }

        private (decimal TamTinh, decimal GiamVoucher, int PointsUsed, decimal GiamDiem, decimal TongThanhToan) ComputeTotals()
        {
            decimal tamTinh = _bill?.TamTinh ?? 0m;
            decimal giamVoucher = _appliedVoucher != null
                ? Math.Round(tamTinh * _appliedVoucher.PhanTramGiam / 100m, 0, MidpointRounding.AwayFromZero)
                : 0m;
            decimal afterVoucher = Math.Max(0m, tamTinh - giamVoucher);

            int maxUsableByAmount = (int)Math.Floor(afterVoucher / 1000m);
            int availablePoints = _bill?.DiemTichLuy ?? 0;
            int maxPoints = Math.Max(0, Math.Min(availablePoints, maxUsableByAmount));

            if (nudPoints.Maximum != maxPoints)
            {
                _suppressPointChange = true;
                nudPoints.Maximum = maxPoints;
                if (nudPoints.Value > maxPoints)
                    nudPoints.Value = maxPoints;
                _suppressPointChange = false;
            }

            int usedPoints = (int)nudPoints.Value;
            decimal giamDiem = usedPoints * 1000m;
            decimal tong = Math.Max(0m, afterVoucher - giamDiem);
            return (tamTinh, giamVoucher, usedPoints, giamDiem, tong);
        }

        private void RecalcTotals()
        {
            var (tamTinh, giamVoucher, _, giamDiem, tong) = ComputeTotals();
            lblTamTinh.Text = $"{tamTinh:N0} đ";
            lblGiamVoucher.Text = giamVoucher > 0 ? $"-{giamVoucher:N0} đ" : "-0 đ";
            lblGiamDiem.Text = giamDiem > 0 ? $"-{giamDiem:N0} đ" : "-0 đ";
            lblTotal.Text = $"{tong:N0} đ";
        }

        private void ApplyMaxPoints()
        {
            if (_bill == null || _bill.DiemTichLuy <= 0) return;
            ComputeTotals();
            _suppressPointChange = true;
            nudPoints.Value = nudPoints.Maximum;
            _suppressPointChange = false;
            RecalcTotals();
        }

        private async Task ApplyVoucherAsync()
        {
            if (_bill == null) return;
            string code = txtVoucher.Value.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(code))
            {
                lblVoucherStatus.Text = "Vui lòng nhập mã khuyến mãi.";
                lblVoucherStatus.ForeColor = CafeTheme.WarningAmber;
                return;
            }

            btnApplyVoucher.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<ApplyVoucherRequest, ApplyVoucherResponse>(
                    "api/payment/validate-voucher",
                    new ApplyVoucherRequest { MaKM = code, TongTien = _bill.TamTinh });

                if (IsDisposed || !IsHandleCreated) return;

                if (!res.Success || res.Data == null)
                {
                    _appliedVoucher = null;
                    lblVoucherStatus.Text = res.Message;
                    lblVoucherStatus.ForeColor = CafeTheme.DangerRed;
                    RecalcTotals();
                    return;
                }

                _appliedVoucher = res.Data;
                txtVoucher.Value = res.Data.MaKM;
                lblVoucherStatus.Text = $"✓ {res.Data.MaKM}: giảm {res.Data.PhanTramGiam}% (-{res.Data.SoTienGiam:N0} đ)";
                lblVoucherStatus.ForeColor = CafeTheme.SuccessGreen;
                RecalcTotals();
                await CreateQrAsync();
            }
            finally
            {
                if (!IsDisposed && !btnApplyVoucher.IsDisposed) btnApplyVoucher.Enabled = true;
            }
        }

        private void ShowModalError(string title, string message)
        {
            if (lblModalError != null && !lblModalError.IsDisposed)
            {
                lblModalError.Text = $"{title}: {message}";
                lblModalError.Visible = true;
            }
            NotificationService.Push(title, message, NotificationKind.Warning);
        }

        private async Task LoadBillAndAutoCreateQrAsync()
        {
            string url = _targetOrderId.HasValue
                ? $"api/payment/bill-by-order/{_targetOrderId.Value}"
                : $"api/payment/bill-by-table/{_maBan}";
            var res = await ApiService.GetAsync<BillSummaryDto>(url);
            if (IsDisposed || !IsHandleCreated) return;

            if (!res.Success || res.Data == null)
            {
                NotificationService.Push("Chưa thể thanh toán", res.Message, NotificationKind.Warning);
                MessageBox.Show(this, res.Message, "Chưa thể thanh toán", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                if (!IsDisposed) BeginInvoke(Close);
                return;
            }

            _bill = res.Data;
            if (IsTakeaway && btnCash != null && !btnCash.IsDisposed)
            {
                btnCash.Text = "Thanh toán tiền mặt tại Quầy khi nhận món";
            }
            dgvItems.Rows.Clear();
            foreach (var it in _bill.Items)
            {
                string title = string.IsNullOrWhiteSpace(it.GhiChu) ? it.TenMon : $"{it.TenMon} ({it.GhiChu})";
                dgvItems.Rows.Add(title, it.SoLuong, $"{it.ThanhTien:N0} đ");
            }

            bool canUsePoints = _bill.MaKH.HasValue && _bill.DiemTichLuy > 0;
            _suppressPointChange = true;
            nudPoints.Enabled = canUsePoints;
            btnMaxPoints.Enabled = canUsePoints;
            nudPoints.Value = 0;
            _suppressPointChange = false;
            lblPointHint.Text = canUsePoints
                ? $"Bạn có {_bill.DiemTichLuy} điểm ({_bill.HangThanhVien ?? "Thành viên"})"
                : "Chưa có điểm tích lũy để quy đổi";
            RecalcTotals();

            // Tự động tạo mã VietQR ngay lập tức
            await CreateQrAsync();
        }

        private async Task RequestCashPaymentAsync()
        {
            if (IsTakeaway)
            {
                NotificationService.Push(
                    "Thanh toán tại Quầy",
                    $"Vui lòng đọc mã đơn #{_targetOrderId} cho Thu ngân để thanh toán tiền mặt khi nhận đồ.",
                    NotificationKind.Info,
                    "track");
                Close();
                return;
            }

            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

            btnCash.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<object, string>($"api/tables/request-payment/{_maBan}", new { });
                if (!res.Success)
                {
                    ShowModalError("Chưa gửi được yêu cầu thanh toán", res.Message);
                    return;
                }

                NotificationService.Push("Đã báo thu ngân", res.Message, NotificationKind.Success);
                Close();
            }
            finally
            {
                if (!btnCash.IsDisposed) btnCash.Enabled = true;
            }
        }

        private async Task CreateQrAsync()
        {
            if (_paymentCompleted) return;
            if (lblModalError != null && !lblModalError.IsDisposed)
                lblModalError.Visible = false;

            btnRefreshQr.Enabled = false;
            badgeAutoStatus.Text = "● Đang tạo mã VietQR...";
            badgeAutoStatus.ApplyTone(CafeTheme.SemanticTone.Info);

            try
            {
                string? previousTxnRef = _txnRef;
                if (!string.IsNullOrEmpty(previousTxnRef))
                {
                    _txnRef = null;
                    _ = PaymentHelper.CancelPendingSessionSafeAsync(previousTxnRef);
                }

                var (_, _, pointsUsed, _, netTotal) = ComputeTotals();
                if (netTotal <= 0)
                {
                    _pollTimer.Stop();
                    _elapsedTimer.Stop();
                    picQr.Image = null;
                    _qrBitmap?.Dispose();
                    _qrBitmap = null;
                    btnOpenVnPay.Visible = false;
                    pnlOpenVnPaySpacer.Visible = false;
                    lblBankInfo.Text = "Đơn hàng sau ưu đãi còn 0 đ";
                    lblTransferCode.Text = "Vui lòng gọi nhân viên / báo quầy xác nhận thanh toán 0 đ";
                    badgeAutoStatus.Text = "● Không cần chuyển khoản QR (Tổng 0 đ)";
                    badgeAutoStatus.ApplyTone(CafeTheme.SemanticTone.Success);
                    return;
                }

                var res = await ApiService.PostAsync<VnPayCreateRequest, VnPayCreateResponse>("api/payment/create-vietqr", new VnPayCreateRequest
                {
                    MaBan = _maBan,
                    MaHD = _targetOrderId,
                    MaKM = _appliedVoucher?.MaKM,
                    DiemSuDung = pointsUsed
                });
                if (IsDisposed || !IsHandleCreated) return;

                if (!res.Success || res.Data == null)
                {
                    badgeAutoStatus.Text = $"✕ {res.Message}";
                    badgeAutoStatus.ApplyTone(CafeTheme.SemanticTone.Danger);
                    ShowModalError("Không thể tạo mã QR", res.Message);
                    return;
                }

                _txnRef = res.Data.TxnRef;
                _paymentUrl = res.Data.PaymentUrl;
                _autoCheckEnabled = res.Data.AutoCheckEnabled;
                _qrCreatedAt = DateTime.Now;

                bool canOpenUrl = !_autoCheckEnabled && !string.IsNullOrWhiteSpace(_paymentUrl);
                btnOpenVnPay.Visible = canOpenUrl;
                pnlOpenVnPaySpacer.Visible = canOpenUrl;

                if (_autoCheckEnabled)
                {
                    lblBankInfo.Text = !string.IsNullOrWhiteSpace(res.Data.AccountNumber)
                        ? $"{res.Data.BankName}  •  STK: {res.Data.AccountNumber}  •  {res.Data.AccountName}"
                        : "Quét mã QR để thanh toán";
                    lblTransferCode.Text = $"Số tiền: {res.Data.SoTienThanhToan:N0} đ   •   Nội dung CK: {res.Data.TxnRef}";
                }
                else
                {
                    lblBankInfo.Text = "Cổng thanh toán VNPAY Sandbox";
                    lblTransferCode.Text = $"Số tiền: {res.Data.SoTienThanhToan:N0} đ   •   Mã GD: {res.Data.TxnRef}";
                }

                await LoadQrImageOrFallbackAsync(res.Data.QrImageUrl, res.Data.QrContent);

                badgeAutoStatus.Text = _autoCheckEnabled
                    ? "● Đang tự động kiểm tra giao dịch... (00:00)"
                    : "● Đang chờ xác nhận từ cổng VNPAY... (00:00)";
                badgeAutoStatus.ApplyTone(CafeTheme.SemanticTone.Info);

                _pollTimer.Start();
                _elapsedTimer.Start();
            }
            finally
            {
                if (!btnRefreshQr.IsDisposed) btnRefreshQr.Enabled = true;
            }
        }

        private async Task LoadQrImageOrFallbackAsync(string? qrImageUrl, string emvFallbackContent)
        {
            Bitmap? loaded = null;
            if (!string.IsNullOrWhiteSpace(qrImageUrl))
            {
                try
                {
                    byte[] bytes = await _qrHttp.GetByteArrayAsync(qrImageUrl);
                    using var ms = new MemoryStream(bytes);
                    using var img = Image.FromStream(ms);
                    loaded = new Bitmap(img);
                }
                catch
                {
                    loaded = null;
                }
            }

            if (loaded == null && !string.IsNullOrWhiteSpace(emvFallbackContent))
            {
                using var qrGen = new QRCodeGenerator();
                using var qrData = qrGen.CreateQrCode(emvFallbackContent, QRCodeGenerator.ECCLevel.Q);
                using var png = new PngByteQRCode(qrData);
                using var ms = new MemoryStream(png.GetGraphic(8));
                using var img = Image.FromStream(ms);
                loaded = new Bitmap(img);
            }

            if (IsDisposed || !IsHandleCreated)
            {
                loaded?.Dispose();
                return;
            }

            picQr.Image = null;
            _qrBitmap?.Dispose();
            _qrBitmap = loaded;
            picQr.Image = _qrBitmap;
        }

        private async Task CheckPaymentStatusBackupAsync()
        {
            if (_paymentCompleted || _isCheckingStatus || string.IsNullOrWhiteSpace(_txnRef)) return;
            _isCheckingStatus = true;
            try
            {
                var res = await ApiService.GetAsync<PaymentStatusCheckDto>($"api/payment/check-status/{Uri.EscapeDataString(_txnRef)}");
                if (IsDisposed || !IsHandleCreated) return;

                if (res.Success && res.Data != null)
                {
                    if (res.Data.IsPaid)
                    {
                        ShowSuccessScreen(res.Data.Receipt, res.Data.TxnRef);
                    }
                    else if (res.Data.IsFailed)
                    {
                        _pollTimer.Stop();
                        _elapsedTimer.Stop();
                        _txnRef = null;
                        badgeAutoStatus.Text = $"✕ {res.Data.StatusMessage}";
                        badgeAutoStatus.ApplyTone(CafeTheme.SemanticTone.Danger);
                        ShowModalError("Không thể hoàn tất đối soát QR", res.Data.StatusMessage);
                    }
                }
            }
            finally
            {
                _isCheckingStatus = false;
            }
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;
            bool match = _targetOrderId.HasValue
                ? evt.PaidOrderIds.Contains(_targetOrderId.Value)
                : _maBan.HasValue && evt.MaBan == _maBan.Value;
            if (!match) return;
            BeginInvoke(() => ShowSuccessScreen(evt.Receipt, evt.MaGiaoDich ?? evt.TxnRef));
        }

        private void HandleTableTransferred(TableTransferredEvent evt)
        {
            if (IsDisposed || !IsHandleCreated || _paymentCompleted || !_maBan.HasValue || evt.FromMaBan != _maBan.Value) return;
            BeginInvoke(() =>
            {
                if (IsDisposed || _paymentCompleted) return;
                _maBan = evt.ToMaBan;
                _tenBan = evt.ToTenBan;
                Text = $"Thanh toán tại bàn — {_tenBan}";
                lblHeaderTitle.Text = $"THANH TOÁN TẠI BÀN — {_tenBan.ToUpper()}";
                lblSub.Text = $"Đã chuyển sang {_tenBan} — Mã VietQR hiện tại vẫn tiếp tục tự động xác nhận!";
            });
        }

        private void HandleTableSessionEnded(TableSessionEndedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated || _paymentCompleted || !_maBan.HasValue || evt.MaBan != _maBan.Value) return;
            BeginInvoke(() =>
            {
                if (IsDisposed || _paymentCompleted) return;
                _pollTimer.Stop();
                _elapsedTimer.Stop();
                string reason = string.IsNullOrWhiteSpace(evt.Reason)
                    ? $"Quầy đã giải phóng {_tenBan}. Phiên thanh toán đã kết thúc."
                    : evt.Reason;
                MessageBox.Show(this, reason, "Phiên bàn đã kết thúc", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (!IsDisposed) Close();
            });
        }

        private void ShowSuccessScreen(CheckoutResultDto? receipt, string? txCode)
        {
            if (_paymentCompleted) return;
            _paymentCompleted = true;
            PaidSuccessfully = true;

            _pollTimer.Stop();
            _elapsedTimer.Stop();

            if (receipt != null && AppSession.CurrentUser != null)
            {
                AppSession.CurrentUser.DiemTichLuy = receipt.TongDiemMoi;
                AppSession.CurrentUser.HangThanhVien = receipt.HangThanhVienMoi ?? AppSession.CurrentUser.HangThanhVien;
            }

            string amountText = receipt != null ? $"{receipt.TongThanhToan:N0} đ" : lblTotal.Text;
            string crmLine = receipt != null && receipt.DiemCongThem > 0
                ? $"\nĐiểm tích lũy cộng thêm: +{receipt.DiemCongThem} điểm (Tổng: {receipt.TongDiemMoi} điểm • Hạng {receipt.HangThanhVienMoi})"
                : string.Empty;

            lblSuccessDetails.Text =
                $"Hệ thống đã tự động xác nhận nhận tiền thành công cho {_tenBan}!\n\n" +
                $"Số tiền đã thanh toán: {amountText}\n" +
                $"Mã giao dịch ngân hàng: {txCode ?? _txnRef ?? "-"}\n" +
                $"Thời gian xác nhận: {DateTime.Now:HH:mm:ss dd/MM/yyyy}" +
                crmLine +
                "\n\nCảm ơn Quý khách và hẹn gặp lại tại The UIT Coffee!";

            pnlSuccessOverlay.Visible = true;
            pnlSuccessOverlay.BringToFront();
            NotificationService.Push(
                "Thanh toán hoàn tất",
                $"Đã thanh toán {amountText} cho {_tenBan} (Mã GD: {txCode ?? _txnRef ?? "-"}).{(receipt != null && receipt.DiemCongThem > 0 ? $" +{receipt.DiemCongThem} điểm thưởng." : "")}",
                NotificationKind.Success);
        }
    }
}
