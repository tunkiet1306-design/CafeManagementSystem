using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcManagerTables : UserControl
    {
        private FlowLayoutPanel flpTables = null!;
        private PillBadge badgeFree = null!, badgeBusy = null!, badgePay = null!, badgeSupport = null!, badgeTakeaway = null!;
        private bool _isRefreshing;
        private bool _pendingRefresh;

        // Inspector cột phải
        private Label lblSelTitle = null!, lblSelMeta = null!, lblSelTotal = null!;
        private PillBadge badgeSelStatus = null!;
        private FlowLayoutPanel flpSelOrders = null!;
        private ComboBox cboTargetTable = null!;
        private RoundedButton btnPay = null!, btnTransfer = null!, btnMerge = null!, btnSplit = null!, btnRelease = null!;

        private List<TableOverviewDto> _tables = new();
        private int? _selectedMaBan;
        private List<OrderDto> _selectedOrders = new();
        private System.Windows.Forms.Timer _blinkTimer = null!;
        private bool _blinkPhase;

        public event Action? DataMutated;

        public UcManagerTables()
        {
            DoubleBuffered = true;
            BuildUI();
            Disposed += (s, e) =>
            {
                _blinkTimer?.Stop();
                _blinkTimer?.Dispose();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "SƠ ĐỒ BÀN & ĐIỀU PHỐI PHỤC VỤ",
                "Theo dõi trạng thái bàn trực tiếp — Chuyển bàn, gộp bàn, tách bàn và thu ngân nhanh");

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 650,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 16, 18, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(98, 36),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await RefreshAsync();

            badgeSupport = new PillBadge { Text = "Hỗ trợ: 0", Size = new Size(92, 30), Margin = new Padding(6, 3, 0, 0) };
            badgeSupport.ApplyTone(CafeTheme.SemanticTone.Danger);
            badgePay = new PillBadge { Text = "Chờ TT: 0", Size = new Size(92, 30), Margin = new Padding(6, 3, 0, 0) };
            badgePay.ApplyTone(CafeTheme.SemanticTone.Warning);
            badgeBusy = new PillBadge { Text = "Có khách: 0", Size = new Size(100, 30), Margin = new Padding(6, 3, 0, 0) };
            badgeBusy.ApplyTone(CafeTheme.SemanticTone.Info);
            badgeFree = new PillBadge { Text = "Trống: 0", Size = new Size(86, 30), Margin = new Padding(6, 3, 0, 0) };
            badgeFree.ApplyTone(CafeTheme.SemanticTone.Success);
            badgeTakeaway = new PillBadge { Text = "Mang về: 0", Size = new Size(102, 30), Margin = new Padding(6, 3, 0, 0) };
            badgeTakeaway.ApplyTone(CafeTheme.SemanticTone.Coffee);

            hdrRight.Controls.AddRange(new Control[] { btnRefresh, badgeSupport, badgePay, badgeBusy, badgeFree, badgeTakeaway });
            header.Controls.Add(hdrRight);

            var mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                ColumnCount = 2,
                RowCount = 1,
                BackColor = CafeTheme.CreamBg
            };
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));

            // LEFT: Lưới sơ đồ bàn
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            flpTables = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.White,
                Padding = new Padding(4)
            };
            leftCard.Controls.Add(flpTables);

            // RIGHT: Bảng điều phối bàn đang chọn
            var rightCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var inspTop = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.Transparent };
            lblSelTitle = new Label
            {
                Text = "Chọn một bàn để xem chi tiết",
                Font = CafeTheme.FontHeading(13.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(0, 0),
                Size = new Size(250, 28)
            };
            badgeSelStatus = new PillBadge
            {
                Text = "CHƯA CHỌN",
                Location = new Point(0, 32),
                Size = new Size(140, 26)
            };
            badgeSelStatus.ApplyTone(CafeTheme.SemanticTone.Neutral);
            lblSelMeta = new Label
            {
                Text = "Nhấn vào thẻ bàn bên trái để điều phối hoặc thanh toán.",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(0, 64),
                AutoSize = true
            };
            inspTop.Controls.AddRange(new Control[] { lblSelTitle, badgeSelStatus, lblSelMeta });

            var inspBottom = new Panel { Dock = DockStyle.Bottom, Height = 242, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            inspBottom.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, 2, inspBottom.Width, 2);
            };

            var bottomStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                BackColor = Color.Transparent
            };
            bottomStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            bottomStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f));
            bottomStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            bottomStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
            bottomStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblSelTotal = new Label
            {
                Text = "Tạm tính bàn: 0 đ",
                Font = CafeTheme.FontHeading(12.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };

            btnPay = new RoundedButton
            {
                Text = "THANH TOÁN & IN BILL 80MM",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 2, 0, 4),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Enabled = false
            };
            btnPay.Click += BtnPay_Click;

            var lblTarget = new Label
            {
                Text = "Chọn bàn đích (để Chuyển / Gộp):",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomLeft
            };

            cboTargetTable = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = CafeTheme.FontBody(9.5f),
                Margin = new Padding(0, 2, 0, 4)
            };

            var actionGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 4, 0, 0)
            };
            actionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            actionGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            actionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            actionGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            btnTransfer = new RoundedButton { Text = "Chuyển bàn", Dock = DockStyle.Fill, Margin = new Padding(0, 0, 4, 4), NormalColor = CafeTheme.InfoBlue, HoverColor = Color.FromArgb(32, 86, 145), Font = CafeTheme.FontBodyBold(9f), Enabled = false };
            btnTransfer.Click += async (s, e) => await TransferTableAsync();

            btnMerge = new RoundedButton { Text = "Gộp bàn", Dock = DockStyle.Fill, Margin = new Padding(4, 0, 0, 4), NormalColor = CafeTheme.WarningAmber, HoverColor = Color.FromArgb(185, 108, 32), Font = CafeTheme.FontBodyBold(9f), Enabled = false };
            btnMerge.Click += async (s, e) => await MergeTableAsync();

            btnSplit = new RoundedButton { Text = "Tách bàn", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 4, 0), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover, Font = CafeTheme.FontBodyBold(9f), Enabled = false };
            btnSplit.Click += async (s, e) => await SplitTableAsync();

            btnRelease = new RoundedButton { Text = "Giải phóng / Kick", Dock = DockStyle.Fill, Margin = new Padding(4, 4, 0, 0), NormalColor = CafeTheme.EspressoMid, HoverColor = CafeTheme.DangerRed, Font = CafeTheme.FontBodyBold(9f), Enabled = false };
            btnRelease.Click += async (s, e) => await ReleaseTableAsync();

            actionGrid.Controls.Add(btnTransfer, 0, 0);
            actionGrid.Controls.Add(btnMerge, 1, 0);
            actionGrid.Controls.Add(btnSplit, 0, 1);
            actionGrid.Controls.Add(btnRelease, 1, 1);

            bottomStack.Controls.Add(lblSelTotal, 0, 0);
            bottomStack.Controls.Add(btnPay, 0, 1);
            bottomStack.Controls.Add(lblTarget, 0, 2);
            bottomStack.Controls.Add(cboTargetTable, 0, 3);
            bottomStack.Controls.Add(actionGrid, 0, 4);
            inspBottom.Controls.Add(bottomStack);

            flpSelOrders = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = CafeTheme.SoftInputBg,
                Padding = new Padding(8)
            };

            rightCard.Controls.Add(flpSelOrders);
            rightCard.Controls.Add(inspBottom);
            rightCard.Controls.Add(inspTop);

            mainLayout.Controls.Add(leftCard, 0, 0);
            mainLayout.Controls.Add(rightCard, 1, 0);

            Controls.Add(mainLayout);
            Controls.Add(header);

            _blinkTimer = new System.Windows.Forms.Timer { Interval = 700 };
            _blinkTimer.Tick += (s, e) =>
            {
                if (_tables.Any(t => t.PendingSupportCount > 0))
                {
                    _blinkPhase = !_blinkPhase;
                    foreach (Control c in flpTables.Controls)
                    {
                        if (c is RoundedPanel rp && rp.Tag is TableOverviewDto t && t.PendingSupportCount > 0)
                        {
                            rp.BorderColor = _blinkPhase ? CafeTheme.DangerRed : CafeTheme.WarningAmber;
                            rp.BorderThickness = _blinkPhase ? 2.6f : 1.5f;
                            rp.Invalidate();
                        }
                    }
                }
            };
            _blinkTimer.Start();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        public async Task RefreshAsync()
        {
            if (_isRefreshing)
            {
                _pendingRefresh = true;
                return;
            }
            _isRefreshing = true;
            try
            {
                do
                {
                    _pendingRefresh = false;
                    var overviewTask = ApiService.GetAsync<List<TableOverviewDto>>("api/tables/overview");
                    var activeOrdersTask = ApiService.GetAsync<List<OrderDto>>("api/orders/active");
                    await Task.WhenAll(overviewTask, activeOrdersTask);
                    if (IsDisposed || !IsHandleCreated) return;

                    var res = overviewTask.Result;
                    if (res.Success && res.Data != null)
                    {
                        _tables = res.Data;
                        badgeFree.Text = $"Trống: {_tables.Count(t => t.TrangThai == TableStatus.Trong)}";
                        badgeBusy.Text = $"Có khách: {_tables.Count(t => t.TrangThai == TableStatus.DangPhucVu)}";
                        badgePay.Text = $"Chờ TT: {_tables.Count(t => t.TrangThai == TableStatus.ChoThanhToan)}";
                        badgeSupport.Text = $"Hỗ trợ: {_tables.Sum(t => t.PendingSupportCount)}";

                        int takeawayCount = activeOrdersTask.Result.Success && activeOrdersTask.Result.Data != null
                            ? activeOrdersTask.Result.Data.Count(o => o.LoaiDon == OrderTypes.MangVe || !o.MaBan.HasValue)
                            : 0;
                        badgeTakeaway.Text = $"Mang về: {takeawayCount}";

                        RenderTableCards();

                        if (_selectedMaBan.HasValue)
                        {
                            var current = _tables.FirstOrDefault(t => t.MaBan == _selectedMaBan.Value);
                            if (current != null)
                                await LoadSelectedTableDetailsAsync(current);
                        }
                    }
                }
                while (_pendingRefresh && !IsDisposed && IsHandleCreated);
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        private void RenderTableCards()
        {
            flpTables.SuspendLayout();
            CafeTheme.DisposeChildren(flpTables);

            foreach (var tb in _tables)
            {
                flpTables.Controls.Add(CreateTableCard(tb));
            }
            flpTables.ResumeLayout();
        }

        private Control CreateTableCard(TableOverviewDto tb)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            bool isSelected = _selectedMaBan == tb.MaBan;
            Color accent = tb.TrangThai switch
            {
                TableStatus.Trong => CafeTheme.SuccessGreen,
                TableStatus.ChoThanhToan => CafeTheme.WarningAmber,
                _ => CafeTheme.DangerRed
            };
            string statusText = tb.TrangThai switch
            {
                TableStatus.Trong => "TRỐNG",
                TableStatus.ChoThanhToan => "CHỜ THANH TOÁN",
                _ => "ĐANG PHỤC VỤ"
            };

            int cw = S(194);
            int ch = S(160);
            var card = new RoundedPanel
            {
                Size = new Size(cw, ch),
                Margin = new Padding(S(8)),
                BorderRadius = S(14),
                FillColor = isSelected ? Color.FromArgb(255, 249, 242) : Color.White,
                BorderColor = tb.PendingSupportCount > 0
                    ? CafeTheme.DangerRed
                    : isSelected ? CafeTheme.EspressoDark : CafeTheme.BorderNormal,
                BorderThickness = isSelected || tb.PendingSupportCount > 0 ? 2.2f : 1.2f,
                TopAccentColor = accent,
                TopAccentHeight = S(8),
                Cursor = Cursors.Hand,
                Tag = tb
            };

            var lblName = new Label
            {
                Text = tb.TenBan,
                Font = CafeTheme.FontHeading(13f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(S(12), S(16)),
                Size = new Size(cw - S(24), S(28)),
                Cursor = Cursors.Hand
            };

            var statusTone = tb.TrangThai switch
            {
                TableStatus.Trong => CafeTheme.SemanticTone.Success,
                TableStatus.ChoThanhToan => CafeTheme.SemanticTone.Warning,
                _ => CafeTheme.SemanticTone.Danger
            };

            var pill = new PillBadge
            {
                Text = statusText,
                Location = new Point(S(12), S(48)),
                Size = new Size(S(142), S(26)),
                Font = new Font("Segoe UI Semibold", 8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            pill.ApplyTone(statusTone);

            string infoLine = tb.ActiveOrderCount > 0
                ? $"{tb.ActiveOrderCount} đơn • {tb.CurrentTotal:N0} đ"
                : (tb.TrangThai == TableStatus.Trong ? "Sẵn sàng đón khách" : "Khách đang xem menu");

            var lblInfo = new Label
            {
                Text = infoLine,
                Font = tb.CurrentTotal > 0 ? CafeTheme.FontBodyBold(9.2f) : CafeTheme.FontSmall(8.6f),
                ForeColor = tb.CurrentTotal > 0 ? CafeTheme.CoffeePrimary : CafeTheme.TextSecondary,
                Location = new Point(S(12), S(84)),
                Size = new Size(cw - S(24), S(24)),
                Cursor = Cursors.Hand
            };

            var alerts = new List<string>();
            if (tb.PendingApprovalCount > 0) alerts.Add($"{tb.PendingApprovalCount} chờ duyệt");
            if (tb.PendingSupportCount > 0) alerts.Add($"{tb.PendingSupportCount} hỗ trợ");
            if (alerts.Count == 0 && !string.IsNullOrWhiteSpace(tb.CustomerName))
                alerts.Add($"Khách: {tb.CustomerName}");

            var lblAlert = new Label
            {
                Text = string.Join("  ", alerts),
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = (tb.PendingSupportCount > 0 || tb.PendingApprovalCount > 0) ? CafeTheme.DangerRed : CafeTheme.TextSecondary,
                Location = new Point(S(12), S(114)),
                Size = new Size(cw - S(24), S(36)),
                Cursor = Cursors.Hand
            };

            EventHandler selectHandler = async (s, e) =>
            {
                _selectedMaBan = tb.MaBan;
                RenderTableCards();
                await LoadSelectedTableDetailsAsync(tb);
            };

            card.Click += selectHandler;
            lblName.Click += selectHandler;
            pill.Click += selectHandler;
            lblInfo.Click += selectHandler;
            lblAlert.Click += selectHandler;

            card.Controls.AddRange(new Control[] { lblName, pill, lblInfo, lblAlert });
            return card;
        }

        private async Task LoadSelectedTableDetailsAsync(TableOverviewDto tb)
        {
            lblSelTitle.Text = tb.TenBan;
            badgeSelStatus.Text = tb.TrangThai switch
            {
                TableStatus.Trong => "BÀN TRỐNG",
                TableStatus.ChoThanhToan => "CHỜ THANH TOÁN",
                _ => "ĐANG PHỤC VỤ"
            };
            badgeSelStatus.ApplyTone(tb.TrangThai switch
            {
                TableStatus.Trong => CafeTheme.SemanticTone.Success,
                TableStatus.ChoThanhToan => CafeTheme.SemanticTone.Warning,
                _ => CafeTheme.SemanticTone.Danger
            });

            lblSelMeta.Text = $"Khách: {tb.CustomerName ?? "Chưa có"}  •  {tb.ActiveOrderCount} đơn hoạt động  •  {tb.PendingSupportCount} gọi hỗ trợ";
            lblSelTotal.Text = $"Tạm tính bàn: {tb.CurrentTotal:N0} đ";

            var otherTables = _tables.Where(t => t.MaBan != tb.MaBan)
                .Select(t => new TargetTableItem(t.MaBan, $"{t.TenBan} ({(t.TrangThai == TableStatus.Trong ? "Trống" : "Có khách")})", t.TrangThai))
                .ToList();
            cboTargetTable.DataSource = otherTables;

            bool occupied = tb.TrangThai != TableStatus.Trong;
            btnPay.Enabled = tb.ActiveOrderCount > 0 && tb.PendingApprovalCount == 0;
            btnPay.Text = tb.PendingApprovalCount > 0
                ? $"Còn {tb.PendingApprovalCount} đơn Chờ duyệt!"
                : "THANH TOÁN & IN BILL 80MM";
            btnTransfer.Enabled = occupied;
            btnMerge.Enabled = occupied;
            btnSplit.Enabled = tb.ActiveOrderCount > 0;
            btnRelease.Enabled = occupied;

            var res = await ApiService.GetAsync<List<OrderDto>>($"api/orders/by-table/{tb.MaBan}");
            if (IsDisposed || !IsHandleCreated) return;

            _selectedOrders = res.Success && res.Data != null
                ? res.Data.Where(o => o.TrangThaiDon != OrderStatus.DaHuy).ToList()
                : new List<OrderDto>();

            flpSelOrders.SuspendLayout();
            CafeTheme.DisposeChildren(flpSelOrders);

            if (_selectedOrders.Count == 0)
            {
                flpSelOrders.Controls.Add(new Label
                {
                    Text = "Bàn hiện chưa có đơn hàng hoạt động.",
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    Padding = new Padding(6, 12, 6, 6),
                    AutoSize = true
                });
            }
            else
            {
                int S(int px) => CafeTheme.Scale(this, px);
                int itemW = Math.Max(S(260), flpSelOrders.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(22));
                foreach (var ord in _selectedOrders)
                {
                    var card = new RoundedPanel
                    {
                        Width = itemW,
                        Height = S(50) + ord.Items.Count * S(26),
                        Margin = new Padding(0, 0, 0, S(8)),
                        BorderRadius = S(10),
                        FillColor = Color.White,
                        BorderColor = CafeTheme.BorderNormal
                    };
                    string st = ord.TrangThaiDon switch
                    {
                        OrderStatus.ChoXacNhan => "Chờ duyệt",
                        OrderStatus.DangPhaChe => "Đang pha chế",
                        OrderStatus.DaHoanThanh => "Đã xong",
                        _ => ord.TrangThaiDon
                    };
                    card.Controls.Add(new Label
                    {
                        Text = $"Đơn #{ord.MaHD} • {st} ({ord.NgayLap:HH:mm})",
                        Font = CafeTheme.FontBodyBold(9f),
                        ForeColor = ord.TrangThaiDon == OrderStatus.ChoXacNhan ? CafeTheme.WarningAmber : CafeTheme.EspressoDark,
                        Location = new Point(S(10), S(8)),
                        Size = new Size(itemW - S(20), S(22))
                    });
                    int iy = S(34);
                    foreach (var line in ord.Items)
                    {
                        card.Controls.Add(new Label
                        {
                            Text = $"• {line.TenMon} x{line.SoLuong} — {line.ThanhTien:N0} đ",
                            Font = CafeTheme.FontSmall(8.5f),
                            ForeColor = CafeTheme.TextPrimary,
                            Location = new Point(S(12), iy),
                            Size = new Size(itemW - S(24), S(22)),
                            AutoEllipsis = true
                        });
                        iy += S(24);
                    }
                    flpSelOrders.Controls.Add(card);
                }
            }

            flpSelOrders.ResumeLayout();
        }

        private async void BtnPay_Click(object? sender, EventArgs e)
        {
            if (!_selectedMaBan.HasValue) return;
            using var dlg = new FrmPaymentDialog(_selectedMaBan.Value);
            dlg.ShowDialog(FindForm());
            await RefreshAsync();
            DataMutated?.Invoke();
        }

        private async Task TransferTableAsync()
        {
            if (!_selectedMaBan.HasValue || cboTargetTable.SelectedItem is not TargetTableItem target) return;
            if (target.TrangThai != TableStatus.Trong)
            {
                NotificationService.Push("Chưa thể chuyển bàn", "Để Chuyển bàn, vui lòng chọn bàn đích có trạng thái (Trống).", NotificationKind.Warning, "tables");
                return;
            }

            var res = await ApiService.PostAsync<TransferTableRequest, string>("api/tables/transfer", new TransferTableRequest
            {
                FromMaBan = _selectedMaBan.Value,
                ToMaBan = target.MaBan
            });
            NotificationService.Push(
                res.Success ? "Chuyển bàn thành công" : "Không thể chuyển bàn",
                res.Message,
                res.Success ? NotificationKind.Success : NotificationKind.Warning,
                "tables");

            if (res.Success)
            {
                _selectedMaBan = target.MaBan;
                await RefreshAsync();
                DataMutated?.Invoke();
            }
        }

        private async Task MergeTableAsync()
        {
            if (!_selectedMaBan.HasValue || cboTargetTable.SelectedItem is not TargetTableItem target) return;
            if (target.TrangThai == TableStatus.Trong)
            {
                NotificationService.Push("Chưa thể gộp bàn", "Để Gộp bàn, vui lòng chọn bàn đích đang Có khách!", NotificationKind.Warning, "tables");
                return;
            }

            var res = await ApiService.PostAsync<MergeTableRequest, string>("api/tables/merge", new MergeTableRequest
            {
                FromMaBan = _selectedMaBan.Value,
                ToMaBan = target.MaBan
            });
            NotificationService.Push(
                res.Success ? "Gộp bàn thành công" : "Không thể gộp bàn",
                res.Message,
                res.Success ? NotificationKind.Success : NotificationKind.Warning,
                "tables");

            if (res.Success)
            {
                _selectedMaBan = target.MaBan;
                await RefreshAsync();
                DataMutated?.Invoke();
            }
        }

        private async Task SplitTableAsync()
        {
            if (!_selectedMaBan.HasValue) return;
            var source = _tables.FirstOrDefault(t => t.MaBan == _selectedMaBan.Value);
            if (source == null) return;

            var emptyTables = _tables.Where(t => t.TrangThai == TableStatus.Trong).ToList();
            if (emptyTables.Count == 0)
            {
                NotificationService.Push("Hết bàn trống", "Hiện không còn bàn Trống nào để tách sang!", NotificationKind.Warning, "tables");
                return;
            }

            using var dlg = new FrmSplitTableDialog(source, _selectedOrders, emptyTables);
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await RefreshAsync();
                DataMutated?.Invoke();
            }
        }

        private async Task ReleaseTableAsync()
        {
            if (!_selectedMaBan.HasValue) return;
            var tb = _tables.FirstOrDefault(t => t.MaBan == _selectedMaBan.Value);
            if (tb == null) return;

            bool force = tb.ActiveOrderCount > 0;
            if (force)
            {
                string confirmMsg =
                    $"{tb.TenBan} hiện đang có {tb.ActiveOrderCount} đơn chưa thanh toán ({tb.CurrentTotal:N0} đ).\n\n" +
                    "Bạn có chắc muốn HỦY toàn bộ đơn đó (tự động hoàn kho nguyên liệu), ĐÓNG phiên máy Khách và giải phóng bàn về Trống không?";
                if (MessageBox.Show(FindForm(), confirmMsg, "Xác nhận giải phóng bàn đang có đơn",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return;
            }

            string endpoint = force
                ? $"api/tables/release/{_selectedMaBan.Value}?force=true"
                : $"api/tables/release/{_selectedMaBan.Value}";

            var res = await ApiService.PostAsync<object, string>(endpoint, new { });
            NotificationService.Push(
                res.Success ? "Đã giải phóng bàn" : "Không thể giải phóng bàn",
                res.Message,
                res.Success ? NotificationKind.Success : NotificationKind.Warning,
                "tables");

            if (res.Success)
            {
                await RefreshAsync();
                DataMutated?.Invoke();
            }
        }

        private sealed record TargetTableItem(int MaBan, string Label, string TrangThai)
        {
            public override string ToString() => Label;
        }
    }
}
