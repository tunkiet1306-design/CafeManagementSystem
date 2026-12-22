using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcShiftReconciliation : UserControl
    {
        private readonly bool _isAdmin;
        private ShiftReconciliationCurrentDto? _currentState;
        private List<ShiftReconciliationDto> _historyList = new();
        private bool _loaded;

        // Top tabs & header actions
        private RoundedButton btnTabCurrent = null!;
        private RoundedButton? btnTabHistory;
        private RoundedButton btnRefreshTop = null!;
        private RoundedButton btnPrintLast = null!;

        // Tab 1: Active cash register
        private Panel pnlTabCurrent = null!;
        private Panel pnlOpenPromptHost = null!;
        private ComboBox cboOpenShift = null!;
        private ModernTextBox txtOpeningFloat = null!;
        private ModernTextBox txtOpeningNote = null!;
        private RoundedButton btnOpenSession = null!;

        private Panel pnlActiveSessionHost = null!;
        private Label lblKpiFloat = null!;
        private Label lblKpiCashRev = null!;
        private Label lblKpiCashSub = null!;
        private Label lblKpiTransferRev = null!;
        private Label lblKpiTransferSub = null!;
        private Label lblKpiExpected = null!;

        private Label lblSessionMeta = null!;
        private Label lblDetailCash = null!;
        private Label lblDetailVietQr = null!;
        private Label lblDetailVnPay = null!;
        private Label lblDetailDiscount = null!;
        private Label lblDetailOrders = null!;
        private Label lblDetailTotalRev = null!;

        private ModernTextBox txtActualCash = null!;
        private PillBadge badgeDiscrepancy = null!;
        private ModernTextBox txtReceiver = null!;
        private ModernTextBox txtCloseNote = null!;
        private CheckBox chkAutoPrintZ = null!;
        private RoundedButton btnCloseSession = null!;

        // Tab 2: Admin history
        private Panel? pnlTabHistory;
        private DateTimePicker? dtpFrom;
        private DateTimePicker? dtpTo;
        private CheckBox? chkOnlyDiff;
        private Label? lblHistorySummary;
        private DataGridView? gridHistory;
        private RoundedButton? btnPrintSelected;

        public UcShiftReconciliation()
        {
            _isAdmin = AppSession.CurrentUser?.RoleId == 1;
            DoubleBuffered = true;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);
            BuildUI();

            Load += async (s, e) =>
            {
                if (_loaded) return;
                _loaded = true;
                await RefreshAsync();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            var header = AdminUiHelper.CreatePageHeader(
                "Đối soát ca làm việc & Giao ca tiền mặt (Z-Report)",
                "Nhập quỹ tiền lẻ đầu ca, tổng hợp doanh thu theo phương thức thanh toán, kiểm đếm thực tế và in biên bản Z-Report 80mm.");

            btnPrintLast = new RoundedButton
            {
                Text = "In Z-Report gần nhất",
                Size = new Size(172, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(8.8f),
                IconKind = CafeTheme.CafeIconKind.Receipt,
                Enabled = false
            };
            btnPrintLast.Click += (s, e) =>
            {
                if (_currentState?.LastClosedSession != null)
                    ReceiptPrintService.ShowZReportPrintPreview(_currentState.LastClosedSession, FindForm());
            };

            btnRefreshTop = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(106, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btnRefreshTop.Click += async (s, e) => await RefreshAsync();

            header.Controls.Add(btnPrintLast);
            header.Controls.Add(btnRefreshTop);
            header.Resize += (s, e) =>
            {
                btnRefreshTop.Location = new Point(Math.Max(340, header.Width - btnRefreshTop.Width - 22), 17);
                btnPrintLast.Location = new Point(Math.Max(160, btnRefreshTop.Left - btnPrintLast.Width - 10), 17);
            };

            // Tab Strip
            var tabStrip = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = CafeTheme.CreamBg,
                Padding = new Padding(22, 8, 22, 6)
            };

            btnTabCurrent = AdminUiHelper.CreateTabButton("Quầy thu ngân & Giao ca", active: true);
            btnTabCurrent.Location = new Point(22, 8);
            btnTabCurrent.Width = 228;
            btnTabCurrent.Click += (s, e) => SwitchTab(showHistory: false);
            tabStrip.Controls.Add(btnTabCurrent);

            if (_isAdmin)
            {
                btnTabHistory = AdminUiHelper.CreateTabButton("Lịch sử đối soát (Admin)", active: false);
                btnTabHistory.Location = new Point(260, 8);
                btnTabHistory.Width = 226;
                btnTabHistory.Click += async (s, e) =>
                {
                    SwitchTab(showHistory: true);
                    await LoadHistoryAsync();
                };
                tabStrip.Controls.Add(btnTabHistory);
            }

            // Content host
            var contentHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(22, 4, 22, 18),
                BackColor = CafeTheme.CreamBg
            };

            BuildCurrentTab();
            contentHost.Controls.Add(pnlTabCurrent);

            if (_isAdmin)
            {
                BuildHistoryTab();
                if (pnlTabHistory != null)
                {
                    pnlTabHistory.Visible = false;
                    contentHost.Controls.Add(pnlTabHistory);
                }
            }

            Controls.Add(contentHost);
            Controls.Add(tabStrip);
            Controls.Add(header);

            ResumeLayout(false);
            PerformLayout();
        }

        private void BuildCurrentTab()
        {
            pnlTabCurrent = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

            // === VIEW A: CHƯA MỞ CA QUẦY THU NGÂN ===
            pnlOpenPromptHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = CafeTheme.CreamBg,
                AutoScroll = true,
                Visible = false
            };

            var openCard = new RoundedPanel
            {
                Size = new Size(640, 405),
                Location = new Point(0, 8),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                TopAccentColor = CafeTheme.CoffeePrimary,
                TopAccentHeight = 4,
                Padding = new Padding(26, 22, 26, 22)
            };

            openCard.Controls.Add(new Label
            {
                Text = "Mở ca quầy thu ngân & Nhận quỹ đầu ca",
                Font = CafeTheme.FontHeading(14f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(26, 22),
                AutoSize = true
            });
            openCard.Controls.Add(new Label
            {
                Text = "Hiện chưa có phiên giao ca nào đang mở. Hãy chọn ca làm việc và nhập số tiền quỹ lẻ trong két để bắt đầu theo dõi doanh thu tự động.",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(26, 52),
                Size = new Size(588, 36),
                UseMnemonic = false
            });

            openCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ca làm việc:", 26, 98));
            cboOpenShift = AdminUiHelper.CreateStyledComboBox(26, 120, 260);
            foreach (var def in ShiftSchedules.All)
                cboOpenShift.Items.Add(def.Name);
            cboOpenShift.SelectedIndex = 0;
            openCard.Controls.Add(cboOpenShift);

            openCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Quỹ tiền mặt đầu ca (VNĐ):", 310, 98));
            txtOpeningFloat = new ModernTextBox
            {
                Location = new Point(310, 120),
                Size = new Size(304, 38),
                Placeholder = "VD: 500000"
            };
            txtOpeningFloat.Value = "500000";
            openCard.Controls.Add(txtOpeningFloat);

            // Preset float quick buttons
            int px = 310;
            foreach (var (label, amt) in new[] { ("500k", 500_000m), ("1 triệu", 1_000_000m), ("2 triệu", 2_000_000m) })
            {
                decimal capturedAmt = amt;
                var btnPreset = new RoundedButton
                {
                    Text = label,
                    Location = new Point(px, 166),
                    Size = new Size(94, 28),
                    BorderRadius = 7,
                    NormalColor = CafeTheme.SoftCoffeeBg,
                    HoverColor = CafeTheme.SoftCoffeeBorder,
                    ForeColor = CafeTheme.SoftCoffeeText,
                    BorderColor = CafeTheme.SoftCoffeeBorder,
                    BorderThickness = 1f,
                    Font = CafeTheme.FontSmall(8.4f)
                };
                btnPreset.Click += (s, e) => txtOpeningFloat.Value = capturedAmt.ToString("0");
                openCard.Controls.Add(btnPreset);
                px += 102;
            }

            openCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ghi chú nhận quầy (tùy chọn):", 26, 208));
            txtOpeningNote = new ModernTextBox
            {
                Location = new Point(26, 232),
                Size = new Size(588, 40),
                Placeholder = "VD: Nhận đủ tiền lẻ 10k/20k/50k từ ca trước..."
            };
            openCard.Controls.Add(txtOpeningNote);

            btnOpenSession = new RoundedButton
            {
                Text = "MỞ CA QUẦY THU NGÂN & NHẬN QUỸ",
                Location = new Point(26, 304),
                Size = new Size(588, 46),
                BorderRadius = 11,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(10.5f)
            };
            btnOpenSession.Click += async (s, e) => await OpenSessionAsync();
            openCard.Controls.Add(btnOpenSession);

            pnlOpenPromptHost.Controls.Add(openCard);

            // === VIEW B: CA QUẦY THU NGÂN ĐANG MỞ ===
            pnlActiveSessionHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = CafeTheme.CreamBg,
                Visible = false
            };

            // 4 KPI Cards Row
            var kpiGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 104,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = CafeTheme.CreamBg,
                Margin = new Padding(0, 0, 0, 12)
            };
            for (int i = 0; i < 4; i++)
                kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            kpiGrid.Controls.Add(CreateKpiCard("QUỸ ĐẦU CA", "0 đ", "Tiền lẻ bàn giao đầu ca", CafeTheme.EspressoMid, out lblKpiFloat, out _), 0, 0);
            kpiGrid.Controls.Add(CreateKpiCard("THU TIỀN MẶT", "0 đ", "0 đơn tiền mặt", CafeTheme.SuccessGreen, out lblKpiCashRev, out lblKpiCashSub), 1, 0);
            kpiGrid.Controls.Add(CreateKpiCard("CHUYỂN KHOẢN (QR/VNPAY)", "0 đ", "VietQR: 0 đ • VNPAY: 0 đ", CafeTheme.InfoBlue, out lblKpiTransferRev, out lblKpiTransferSub), 2, 0);
            kpiGrid.Controls.Add(CreateKpiCard("TIỀN MẶT KỲ VỌNG", "0 đ", "Quỹ đầu ca + Thu tiền mặt", CafeTheme.CaramelAccent, out lblKpiExpected, out _), 3, 0);

            // 2-Column Body: Left = Live Revenue Breakdown, Right = Cash Count & Close Z-Report
            var splitBody = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(0, 12, 0, 0),
                BackColor = CafeTheme.CreamBg
            };
            splitBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
            splitBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));

            // Left Card: Breakdown
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(20, 16, 20, 16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            leftCard.Controls.Add(new Label
            {
                Text = "Tổng hợp doanh thu trực tiếp trong ca",
                Font = CafeTheme.FontSubHeading(11.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(20, 16),
                AutoSize = true
            });

            lblSessionMeta = new Label
            {
                Text = "Đang tải thông tin ca...",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(20, 42),
                Size = new Size(460, 36),
                UseMnemonic = false
            };
            leftCard.Controls.Add(lblSessionMeta);

            int ry = 92;
            AddDetailRow(leftCard, "Doanh thu Tiền mặt:", ref ry, out lblDetailCash, CafeTheme.SuccessGreen);
            AddDetailRow(leftCard, "Doanh thu VietQR (SePay):", ref ry, out lblDetailVietQr, CafeTheme.InfoBlue);
            AddDetailRow(leftCard, "Doanh thu VNPAY:", ref ry, out lblDetailVnPay, CafeTheme.InfoBlue);
            AddDetailRow(leftCard, "Tổng giảm giá (Voucher / CRM):", ref ry, out lblDetailDiscount, CafeTheme.WarningAmber);
            AddDetailRow(leftCard, "Đơn đã thanh toán / Đơn hủy:", ref ry, out lblDetailOrders, CafeTheme.TextPrimary);

            var divider = new Panel { Location = new Point(20, ry + 4), Size = new Size(430, 1), BackColor = CafeTheme.BorderNormal, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            leftCard.Controls.Add(divider);
            ry += 16;

            AddDetailRow(leftCard, "TỔNG DOANH THU CA:", ref ry, out lblDetailTotalRev, CafeTheme.EspressoDark, boldValue: true);

            var btnPreviewDraftZ = new RoundedButton
            {
                Text = "Xem thử Phiếu tạm tính (X-Report)",
                Location = new Point(20, ry + 18),
                Size = new Size(260, 36),
                BorderRadius = 9,
                NormalColor = CafeTheme.SoftCoffeeBg,
                HoverColor = CafeTheme.SoftCoffeeBorder,
                ForeColor = CafeTheme.SoftCoffeeText,
                BorderColor = CafeTheme.SoftCoffeeBorder,
                BorderThickness = 1f,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnPreviewDraftZ.Click += (s, e) =>
            {
                if (_currentState?.CurrentOpenSession != null)
                    ReceiptPrintService.ShowZReportPrintPreview(_currentState.CurrentOpenSession, FindForm());
            };
            leftCard.Controls.Add(btnPreviewDraftZ);

            // Right Card: Cash Count & Close Z-Report
            var rightCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(10, 0, 0, 0),
                Padding = new Padding(20, 16, 20, 16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            rightCard.Controls.Add(new Label
            {
                Text = "Kiểm đếm cuối ca & Chốt biên bản giao ca (Z-Report)",
                Font = CafeTheme.FontSubHeading(11.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(20, 16),
                AutoSize = true
            });

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Tiền mặt thực tế đếm được trong két (VNĐ):", 20, 54));
            txtActualCash = new ModernTextBox
            {
                Location = new Point(20, 76),
                Size = new Size(340, 42),
                Placeholder = "Nhập số tiền mặt thực tế đếm được..."
            };
            txtActualCash.ValueChanged += (s, e) => UpdateLiveDiscrepancyBadge();
            rightCard.Controls.Add(txtActualCash);

            var btnFillExpected = new RoundedButton
            {
                Text = "Điền bằng kỳ vọng",
                Location = new Point(370, 78),
                Size = new Size(138, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.SoftCoffeeBg,
                HoverColor = CafeTheme.SoftCoffeeBorder,
                ForeColor = CafeTheme.SoftCoffeeText,
                BorderColor = CafeTheme.SoftCoffeeBorder,
                BorderThickness = 1f,
                Font = CafeTheme.FontBodyBold(8.6f)
            };
            btnFillExpected.Click += (s, e) =>
            {
                if (_currentState?.CurrentOpenSession != null)
                    txtActualCash.Value = _currentState.CurrentOpenSession.TienMatKyVong.ToString("0");
            };
            rightCard.Controls.Add(btnFillExpected);

            badgeDiscrepancy = new PillBadge
            {
                Text = "Nhập tiền mặt thực đếm để tính chênh lệch quỹ",
                Location = new Point(20, 128),
                Size = new Size(488, 32),
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            badgeDiscrepancy.ApplyTone(CafeTheme.SemanticTone.Neutral);
            rightCard.Controls.Add(badgeDiscrepancy);

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Người nhận bàn giao ca sau (tùy chọn):", 20, 174));
            txtReceiver = new ModernTextBox
            {
                Location = new Point(20, 196),
                Size = new Size(488, 38),
                Placeholder = "VD: Nguyễn Văn Quản Lý hoặc Thu ngân Ca Chiều..."
            };
            rightCard.Controls.Add(txtReceiver);

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ghi chú giao ca / Giải trình chênh lệch:", 20, 244));
            txtCloseNote = new ModernTextBox
            {
                Location = new Point(20, 266),
                Size = new Size(488, 38),
                Placeholder = "VD: Đã trích 100k mua đá viên (có hóa đơn kèm)..."
            };
            rightCard.Controls.Add(txtCloseNote);

            chkAutoPrintZ = new CheckBox
            {
                Text = "Tự động mở xem trước & in phiếu Z-Report 80mm ngay sau khi chốt ca",
                Location = new Point(20, 314),
                Size = new Size(488, 24),
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextPrimary,
                Checked = true
            };
            rightCard.Controls.Add(chkAutoPrintZ);

            btnCloseSession = new RoundedButton
            {
                Text = "CHỐT CA & LƯU BIÊN BẢN Z-REPORT",
                Location = new Point(20, 350),
                Size = new Size(488, 46),
                BorderRadius = 11,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(10.3f)
            };
            btnCloseSession.Click += async (s, e) => await CloseSessionAsync();
            rightCard.Controls.Add(btnCloseSession);

            splitBody.Controls.Add(leftCard, 0, 0);
            splitBody.Controls.Add(rightCard, 1, 0);

            pnlActiveSessionHost.Controls.Add(splitBody);
            pnlActiveSessionHost.Controls.Add(kpiGrid);

            pnlTabCurrent.Controls.Add(pnlActiveSessionHost);
            pnlTabCurrent.Controls.Add(pnlOpenPromptHost);
        }

        private void BuildHistoryTab()
        {
            pnlTabHistory = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

            var filterBar = new RoundedPanel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                Margin = new Padding(0, 0, 0, 10)
            };

            filterBar.Controls.Add(AdminUiHelper.CreateFieldLabel("Từ ngày:", 16, 21));
            dtpFrom = new DateTimePicker
            {
                Location = new Point(80, 17),
                Width = 126,
                Format = DateTimePickerFormat.Short,
                Value = DateTime.Today.AddDays(-30)
            };
            filterBar.Controls.Add(dtpFrom);

            filterBar.Controls.Add(AdminUiHelper.CreateFieldLabel("Đến ngày:", 220, 21));
            dtpTo = new DateTimePicker
            {
                Location = new Point(292, 17),
                Width = 126,
                Format = DateTimePickerFormat.Short,
                Value = DateTime.Today
            };
            filterBar.Controls.Add(dtpTo);

            chkOnlyDiff = new CheckBox
            {
                Text = "Chỉ hiện ca lệch quỹ",
                Location = new Point(434, 19),
                AutoSize = true,
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextPrimary
            };
            filterBar.Controls.Add(chkOnlyDiff);

            var btnLoadHist = new RoundedButton
            {
                Text = "Lọc lịch sử",
                Location = new Point(594, 13),
                Size = new Size(112, 34),
                BorderRadius = 9,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnLoadHist.Click += async (s, e) => await LoadHistoryAsync();
            filterBar.Controls.Add(btnLoadHist);

            btnPrintSelected = new RoundedButton
            {
                Text = "In Z-Report 80mm",
                Location = new Point(718, 13),
                Size = new Size(154, 34),
                BorderRadius = 9,
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(9f),
                IconKind = CafeTheme.CafeIconKind.Receipt,
                Enabled = false
            };
            btnPrintSelected.Click += async (s, e) => await PrintSelectedHistoryAsync();
            filterBar.Controls.Add(btnPrintSelected);

            lblHistorySummary = new Label
            {
                Dock = DockStyle.Top,
                Height = 30,
                Text = "Đang tải lịch sử đối soát ca...",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.EspressoDark,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(4, 4, 4, 2)
            };

            var gridHost = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                Padding = new Padding(8)
            };

            gridHistory = AdminUiHelper.CreateFlatGrid();
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaGiaoCa", HeaderText = "Mã", FillWeight = 7 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenCa", HeaderText = "Ca trực", FillWeight = 11 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNV", HeaderText = "Thu ngân", FillWeight = 14 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "ThoiGian", HeaderText = "Mở → Chốt", FillWeight = 17 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "TongDoanhThu", HeaderText = "Tổng DT", FillWeight = 11 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "TienMatKyVong", HeaderText = "TM kỳ vọng", FillWeight = 11 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "TienMatThucTe", HeaderText = "TM thực đếm", FillWeight = 11 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "ChenhLech", HeaderText = "Chênh lệch", FillWeight = 11 });
            gridHistory.Columns.Add(new DataGridViewTextBoxColumn { Name = "TrangThai", HeaderText = "Trạng thái", FillWeight = 9 });

            gridHistory.SelectionChanged += (s, e) =>
            {
                if (btnPrintSelected != null)
                    btnPrintSelected.Enabled = gridHistory.SelectedRows.Count > 0;
            };
            gridHistory.CellDoubleClick += async (s, e) =>
            {
                if (e.RowIndex >= 0)
                    await PrintSelectedHistoryAsync();
            };

            gridHost.Controls.Add(gridHistory);
            pnlTabHistory.Controls.Add(gridHost);
            pnlTabHistory.Controls.Add(lblHistorySummary);
            pnlTabHistory.Controls.Add(filterBar);
        }

        private static RoundedPanel CreateKpiCard(string title, string value, string sub, Color accent, out Label valueLbl, out Label subLbl)
        {
            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                TopAccentColor = accent,
                TopAccentHeight = 4
            };

            card.Controls.Add(new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 8.0f, FontStyle.Bold),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(14, 12),
                AutoSize = true
            });

            valueLbl = new Label
            {
                Text = value,
                Font = new Font("Segoe UI", 15.5f, FontStyle.Bold),
                ForeColor = accent,
                Location = new Point(14, 34),
                Size = new Size(240, 32),
                AutoEllipsis = true
            };
            card.Controls.Add(valueLbl);

            subLbl = new Label
            {
                Text = sub,
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(14, 70),
                Size = new Size(240, 20),
                AutoEllipsis = true
            };
            card.Controls.Add(subLbl);

            return card;
        }

        private static void AddDetailRow(Panel host, string caption, ref int y, out Label valueLbl, Color valueColor, bool boldValue = false)
        {
            host.Controls.Add(new Label
            {
                Text = caption,
                Font = boldValue ? CafeTheme.FontBodyBold(10f) : CafeTheme.FontBody(9.5f),
                ForeColor = boldValue ? CafeTheme.EspressoDark : CafeTheme.TextSecondary,
                Location = new Point(20, y),
                Size = new Size(230, 24),
                UseMnemonic = false
            });

            valueLbl = new Label
            {
                Text = "0 đ",
                Font = boldValue ? CafeTheme.FontHeading(11.5f) : CafeTheme.FontBodyBold(9.8f),
                ForeColor = valueColor,
                Location = new Point(256, y),
                Size = new Size(195, 24),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                UseMnemonic = false
            };
            host.Controls.Add(valueLbl);
            y += 32;
        }

        private void SwitchTab(bool showHistory)
        {
            AdminUiHelper.SetTabButtonState(btnTabCurrent, !showHistory);
            if (btnTabHistory != null)
                AdminUiHelper.SetTabButtonState(btnTabHistory, showHistory);

            pnlTabCurrent.Visible = !showHistory;
            if (pnlTabHistory != null)
                pnlTabHistory.Visible = showHistory;
        }

        public async Task RefreshAsync()
        {
            var res = await ApiService.GetAsync<ShiftReconciliationCurrentDto>("api/shift-reconciliation/current");
            if (IsDisposed) return;

            if (!res.Success || res.Data == null)
            {
                NotificationService.Push("Lỗi tải đối soát ca", res.Message, NotificationKind.Warning, "reconciliation");
                return;
            }

            _currentState = res.Data;
            btnPrintLast.Enabled = _currentState.LastClosedSession != null;

            if (_currentState.CurrentOpenSession == null)
            {
                pnlActiveSessionHost.Visible = false;
                pnlOpenPromptHost.Visible = true;

                int idx = Array.FindIndex(ShiftSchedules.All, s =>
                    s.Name.Equals(_currentState.SuggestedShiftName, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0 && idx < cboOpenShift.Items.Count)
                    cboOpenShift.SelectedIndex = idx;

                if (string.IsNullOrWhiteSpace(txtOpeningFloat.Value) || txtOpeningFloat.Value == "500000")
                    txtOpeningFloat.Value = _currentState.SuggestedOpeningFloat.ToString("0");
            }
            else
            {
                var cur = _currentState.CurrentOpenSession;
                pnlOpenPromptHost.Visible = false;
                pnlActiveSessionHost.Visible = true;

                lblKpiFloat.Text = $"{cur.QuyDauCa:N0} đ";
                lblKpiCashRev.Text = $"{cur.DoanhThuTienMat:N0} đ";
                lblKpiCashSub.Text = $"{cur.SoDonTienMat} đơn thanh toán tiền mặt";
                decimal transferTotal = cur.DoanhThuVietQR + cur.DoanhThuVnPay;
                lblKpiTransferRev.Text = $"{transferTotal:N0} đ";
                lblKpiTransferSub.Text = $"VietQR: {cur.DoanhThuVietQR:N0} • VNPAY: {cur.DoanhThuVnPay:N0}";
                lblKpiExpected.Text = $"{cur.TienMatKyVong:N0} đ";

                lblSessionMeta.Text = $"Mã phiên: #GC-{cur.MaGiaoCa:D4}  •  Ca: {cur.TenCa}  •  Mở bởi: {cur.TenNV}\n" +
                                      $"Mở quầy lúc: {cur.ThoiGianMo:HH:mm dd/MM/yyyy}  •  Cập nhật số liệu lúc: {DateTime.Now:HH:mm:ss}";

                lblDetailCash.Text = $"{cur.DoanhThuTienMat:N0} đ ({cur.SoDonTienMat} đơn)";
                lblDetailVietQr.Text = $"{cur.DoanhThuVietQR:N0} đ ({cur.SoDonVietQR} đơn)";
                lblDetailVnPay.Text = $"{cur.DoanhThuVnPay:N0} đ ({cur.SoDonVnPay} đơn)";
                lblDetailDiscount.Text = $"-{cur.TongGiamGia:N0} đ";
                lblDetailOrders.Text = $"{cur.SoDonDaThanhToan} thành công / {cur.SoDonHuy} hủy";
                lblDetailTotalRev.Text = $"{cur.TongDoanhThu:N0} đ";

                UpdateLiveDiscrepancyBadge();
            }

            if (_isAdmin && pnlTabHistory?.Visible == true)
                await LoadHistoryAsync();
        }

        private void UpdateLiveDiscrepancyBadge()
        {
            var cur = _currentState?.CurrentOpenSession;
            if (cur == null) return;

            if (!AdminUiHelper.ParseQuantity(txtActualCash.Value, out decimal actual) || actual < 0)
            {
                badgeDiscrepancy.Text = $"Tiền mặt kỳ vọng: {cur.TienMatKyVong:N0} đ — Nhập số tiền thực đếm";
                badgeDiscrepancy.ApplyTone(CafeTheme.SemanticTone.Neutral);
                return;
            }

            decimal diff = actual - cur.TienMatKyVong;
            if (diff == 0m)
            {
                badgeDiscrepancy.Text = "✓ KHỚP QUỸ TUYỆT ĐỐI (Chênh lệch: 0 đ)";
                badgeDiscrepancy.ApplyTone(CafeTheme.SemanticTone.Success);
            }
            else if (diff > 0m)
            {
                badgeDiscrepancy.Text = $"▲ THỪA TIỀN MẶT: +{diff:N0} đ so với kỳ vọng ({cur.TienMatKyVong:N0} đ)";
                badgeDiscrepancy.ApplyTone(CafeTheme.SemanticTone.Warning);
            }
            else
            {
                badgeDiscrepancy.Text = $"▼ THIẾU TIỀN MẶT: {diff:N0} đ so với kỳ vọng ({cur.TienMatKyVong:N0} đ)";
                badgeDiscrepancy.ApplyTone(CafeTheme.SemanticTone.Danger);
            }
        }

        private async Task OpenSessionAsync()
        {
            if (!AdminUiHelper.ParseQuantity(txtOpeningFloat.Value, out decimal openingFloat) || openingFloat < 0m)
            {
                MessageBox.Show(FindForm(), "Vui lòng nhập số tiền quỹ đầu ca hợp lệ (>= 0).", "Thiếu thông tin",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnOpenSession.Enabled = false;
            btnOpenSession.Text = "Đang mở ca quầy thu ngân...";
            try
            {
                var req = new OpenShiftCashSessionRequest
                {
                    QuyDauCa = openingFloat,
                    TenCa = cboOpenShift.SelectedItem?.ToString(),
                    GhiChu = string.IsNullOrWhiteSpace(txtOpeningNote.Value) ? null : txtOpeningNote.Value.Trim()
                };

                var res = await ApiService.PostAsync<OpenShiftCashSessionRequest, ShiftReconciliationDto>(
                    "api/shift-reconciliation/open", req);
                if (IsDisposed) return;

                if (!res.Success || res.Data == null)
                {
                    MessageBox.Show(FindForm(), res.Message, "Không thể mở ca thu ngân",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                txtOpeningNote.ClearValue();
                NotificationService.Push("Đã mở quầy thu ngân", res.Message, NotificationKind.Success, "reconciliation");
                await RefreshAsync();
            }
            finally
            {
                if (!IsDisposed && !btnOpenSession.IsDisposed)
                {
                    btnOpenSession.Enabled = true;
                    btnOpenSession.Text = "MỞ CA QUẦY THU NGÂN & NHẬN QUỸ";
                }
            }
        }

        private async Task CloseSessionAsync()
        {
            var cur = _currentState?.CurrentOpenSession;
            if (cur == null) return;

            if (!AdminUiHelper.ParseQuantity(txtActualCash.Value, out decimal actualCash) || actualCash < 0m)
            {
                MessageBox.Show(FindForm(), "Vui lòng nhập số tiền mặt thực tế kiểm đếm được (>= 0).", "Thiếu số tiền kiểm đếm",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            decimal previewDiff = actualCash - cur.TienMatKyVong;
            string confirmMsg = previewDiff == 0m
                ? $"Xác nhận chốt biên bản giao ca {cur.TenCa}?\n\n• Tiền mặt kỳ vọng: {cur.TienMatKyVong:N0} đ\n• Thực đếm: {actualCash:N0} đ\n• Chênh lệch: 0 đ (Khớp quỹ)"
                : $"Cảnh báo chênh lệch quỹ giao ca ({cur.TenCa}):\n\n• Tiền mặt kỳ vọng: {cur.TienMatKyVong:N0} đ\n• Thực đếm: {actualCash:N0} đ\n• Chênh lệch: {(previewDiff > 0 ? "+" : "")}{previewDiff:N0} đ\n\nBạn có chắc chắn muốn chốt ca với mức chênh lệch này không?";

            if (MessageBox.Show(FindForm(), confirmMsg, "Xác nhận chốt giao ca (Z-Report)",
                MessageBoxButtons.YesNo, previewDiff == 0m ? MessageBoxIcon.Question : MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            btnCloseSession.Enabled = false;
            btnCloseSession.Text = "Đang chốt biên bản giao ca...";
            try
            {
                var req = new CloseShiftCashSessionRequest
                {
                    MaGiaoCa = cur.MaGiaoCa,
                    TienMatThucTe = actualCash,
                    NguoiNhanCa = string.IsNullOrWhiteSpace(txtReceiver.Value) ? null : txtReceiver.Value.Trim(),
                    GhiChu = string.IsNullOrWhiteSpace(txtCloseNote.Value) ? null : txtCloseNote.Value.Trim()
                };

                var res = await ApiService.PostAsync<CloseShiftCashSessionRequest, ShiftReconciliationDto>(
                    "api/shift-reconciliation/close", req);
                if (IsDisposed) return;

                if (!res.Success || res.Data == null)
                {
                    MessageBox.Show(FindForm(), res.Message, "Chốt giao ca thất bại",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var finalized = res.Data;
                txtActualCash.ClearValue();
                txtReceiver.ClearValue();
                txtCloseNote.ClearValue();

                NotificationService.Push(
                    "Đã chốt biên bản giao ca",
                    res.Message,
                    (finalized.ChenhLech ?? 0m) == 0m ? NotificationKind.Success : NotificationKind.Warning,
                    "reconciliation");

                await RefreshAsync();

                if (chkAutoPrintZ.Checked)
                {
                    ReceiptPrintService.ShowZReportPrintPreview(finalized, FindForm());
                }
            }
            finally
            {
                if (!IsDisposed && !btnCloseSession.IsDisposed)
                {
                    btnCloseSession.Enabled = true;
                    btnCloseSession.Text = "CHỐT CA & LƯU BIÊN BẢN Z-REPORT";
                }
            }
        }

        private async Task LoadHistoryAsync()
        {
            if (!_isAdmin || dtpFrom == null || dtpTo == null || gridHistory == null || lblHistorySummary == null) return;

            string fromStr = dtpFrom.Value.ToString("yyyy-MM-dd");
            string toStr = dtpTo.Value.ToString("yyyy-MM-dd");
            bool onlyDiff = chkOnlyDiff?.Checked ?? false;

            var res = await ApiService.GetAsync<List<ShiftReconciliationDto>>(
                $"api/shift-reconciliation/history?from={fromStr}&to={toStr}&onlyDiscrepancy={onlyDiff.ToString().ToLowerInvariant()}");
            if (IsDisposed) return;

            if (!res.Success || res.Data == null)
            {
                lblHistorySummary.Text = $"Không tải được lịch sử: {res.Message}";
                return;
            }

            _historyList = res.Data;
            gridHistory.Rows.Clear();

            foreach (var r in _historyList)
            {
                string timeRange = r.ThoiGianDong.HasValue
                    ? $"{r.ThoiGianMo:dd/MM HH:mm} → {r.ThoiGianDong:HH:mm}"
                    : $"{r.ThoiGianMo:dd/MM HH:mm} → Đang mở";

                string actualStr = r.TienMatThucTe.HasValue ? $"{r.TienMatThucTe.Value:N0} đ" : "-";
                string diffStr = r.ChenhLech.HasValue
                    ? (r.ChenhLech.Value == 0m ? "0 đ (Khớp)" : $"{(r.ChenhLech.Value > 0m ? "+" : "")}{r.ChenhLech.Value:N0} đ")
                    : "-";
                string statusStr = r.TrangThai == "DaChot" ? "Đã chốt" : "Đang mở";

                int rowIdx = gridHistory.Rows.Add(
                    $"#GC-{r.MaGiaoCa:D4}",
                    r.TenCa,
                    r.TenNV,
                    timeRange,
                    $"{r.TongDoanhThu:N0} đ",
                    $"{r.TienMatKyVong:N0} đ",
                    actualStr,
                    diffStr,
                    statusStr);

                var row = gridHistory.Rows[rowIdx];
                row.Tag = r;
                if (r.ChenhLech.HasValue && r.ChenhLech.Value != 0m)
                {
                    row.Cells["ChenhLech"].Style.ForeColor = r.ChenhLech.Value < 0m ? CafeTheme.DangerRed : CafeTheme.WarningAmber;
                    row.Cells["ChenhLech"].Style.Font = CafeTheme.FontBodyBold(9.2f);
                }
                else if (r.TrangThai == "DaChot")
                {
                    row.Cells["ChenhLech"].Style.ForeColor = CafeTheme.SuccessGreen;
                }
            }

            int closedCount = _historyList.Count(x => x.TrangThai == "DaChot");
            int balancedCount = _historyList.Count(x => x.TrangThai == "DaChot" && (x.ChenhLech ?? 0m) == 0m);
            decimal totalRev = _historyList.Sum(x => x.TongDoanhThu);
            decimal netDiff = _historyList.Where(x => x.ChenhLech.HasValue).Sum(x => x.ChenhLech!.Value);

            lblHistorySummary.Text = $"Tổng: {_historyList.Count} phiên ({closedCount} đã chốt, {balancedCount} khớp quỹ 100%)  •  Tổng doanh thu: {totalRev:N0} đ  •  Chênh lệch lũy kế: {(netDiff > 0 ? "+" : "")}{netDiff:N0} đ";
            if (btnPrintSelected != null)
                btnPrintSelected.Enabled = gridHistory.SelectedRows.Count > 0;
        }

        private async Task PrintSelectedHistoryAsync()
        {
            if (gridHistory == null || gridHistory.SelectedRows.Count == 0) return;
            if (gridHistory.SelectedRows[0].Tag is not ShiftReconciliationDto selected) return;

            var detailRes = await ApiService.GetAsync<ShiftReconciliationDto>($"api/shift-reconciliation/{selected.MaGiaoCa}");
            if (IsDisposed) return;

            var toPrint = detailRes.Success && detailRes.Data != null ? detailRes.Data : selected;
            ReceiptPrintService.ShowZReportPrintPreview(toPrint, FindForm());
        }
    }
}
