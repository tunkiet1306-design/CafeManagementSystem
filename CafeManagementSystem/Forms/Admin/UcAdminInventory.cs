using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Globalization;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminInventory : UserControl
    {
        private RoundedButton btnTabStock = null!, btnTabSlips = null!;
        private Panel pnlTabStock = null!, pnlTabSlips = null!;

        // Tab 1: Tồn kho, Giá vốn & Dự báo hết hàng thông minh (7 ngày)
        private ModernTextBox txtSearch = null!;
        private CheckBox chkLowOnly = null!;
        private Label lblLowCount = null!;
        private Label lblForecastSummary = null!;
        private DataGridView dgvIngredients = null!;

        private Label lblSlipSelectedIng = null!;
        private Label lblSlipTotal = null!;
        private RadioButton radNhap = null!, radXuat = null!;
        private ModernTextBox txtSlipQty = null!, txtSlipPrice = null!, txtSlipNote = null!;
        private RoundedButton btnApplySuggested = null!;

        private ModernTextBox txtIngName = null!, txtIngUnit = null!, txtIngStock = null!, txtIngMin = null!;
        private ModernTextBox txtIngSupplier = null!, txtIngPrice = null!;

        // Tab 2: Lịch sử phiếu kho
        private ComboBox cboSlipTypeFilter = null!;
        private DataGridView dgvSlips = null!;

        private List<IngredientDto> _ingredients = new();
        private List<StockSlipDto> _slips = new();
        private int? _selectedIngId;
        private bool _suppressSelection;

        public UcAdminInventory()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadAllAsync();
            SignalRService.OnLowStockWarning += HandleLowStockSignal;
            Disposed += (s, e) => SignalRService.OnLowStockWarning -= HandleLowStockSignal;
        }

        private void HandleLowStockSignal(LowStockAlertDto _)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(async () => await LoadIngredientsAsync());
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ KHO NGUYÊN LIỆU, GIÁ VỐN & DỰ BÁO HẾT HÀNG",
                "Đơn giá nhập, nhà cung cấp, tốc độ tiêu thụ 7 ngày, dự báo ngày tồn kho còn lại & gợi ý nhập hàng thông minh");

            var hdrTabs = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 480,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 16, 18, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            btnTabSlips = AdminUiHelper.CreateTabButton("2. Lịch sử phiếu kho", false);
            btnTabSlips.Margin = new Padding(10, 0, 0, 0);
            btnTabSlips.Click += (s, e) => SwitchTab(false);

            btnTabStock = AdminUiHelper.CreateTabButton("1. Tồn kho & Dự báo 7N", true);
            btnTabStock.Margin = new Padding(0);
            btnTabStock.Click += (s, e) => SwitchTab(true);

            hdrTabs.Controls.Add(btnTabSlips);
            hdrTabs.Controls.Add(btnTabStock);
            header.Controls.Add(hdrTabs);

            var host = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 12, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            pnlTabStock = BuildStockTab();
            pnlTabSlips = BuildSlipsTab();
            pnlTabSlips.Visible = false;

            host.Controls.Add(pnlTabStock);
            host.Controls.Add(pnlTabSlips);

            Controls.Add(host);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private Panel BuildStockTab()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35f));

            // LEFT: Bảng nguyên liệu & Dự báo hết hàng 7 ngày
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var filterBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.Transparent };
            txtSearch = new ModernTextBox
            {
                Location = new Point(0, 4),
                Size = new Size(210, 36),
                Placeholder = "Tìm NL hoặc nhà CC..."
            };
            AdminUiHelper.AttachSearchDebounce(this, txtSearch, LoadIngredientsAsync, 300);

            chkLowOnly = new CheckBox
            {
                Text = "Cần nhập gấp",
                Location = new Point(220, 11),
                AutoSize = true,
                Font = CafeTheme.FontBodyBold(9.0f),
                ForeColor = CafeTheme.DangerRed
            };
            chkLowOnly.CheckedChanged += async (s, e) => await LoadIngredientsAsync();

            lblLowCount = new Label
            {
                Text = "Khẩn cấp: 0",
                Location = new Point(338, 12),
                AutoSize = true,
                Font = CafeTheme.FontBodyBold(8.8f),
                ForeColor = CafeTheme.DangerRed
            };

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Dock = DockStyle.Right,
                Width = 92,
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await LoadAllAsync();

            filterBar.Padding = new Padding(0, 4, 0, 4);
            filterBar.Controls.AddRange(new Control[] { txtSearch, chkLowOnly, lblLowCount, btnRefresh });

            lblForecastSummary = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Text = "Đang tính tốc độ tiêu thụ 7 ngày & dự báo tồn kho...",
                Font = CafeTheme.FontSmall(8.4f),
                ForeColor = CafeTheme.EspressoMid,
                TextAlign = ContentAlignment.MiddleLeft
            };

            dgvIngredients = AdminUiHelper.CreateFlatGrid();
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNL", HeaderText = "Mã", FillWeight = 6 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNL", HeaderText = "Nguyên liệu", FillWeight = 21 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonViTinh", HeaderText = "ĐVT", FillWeight = 7 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuongTon", HeaderText = "Tồn kho", FillWeight = 11 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonGiaNhap", HeaderText = "Giá nhập", FillWeight = 11 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "TieuThuNgay", HeaderText = "TB/ngày (7N)", FillWeight = 11 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "ConLai", HeaderText = "Dự báo", FillWeight = 17 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "GoiYNhap", HeaderText = "Gợi ý nhập", FillWeight = 13 });
            dgvIngredients.SelectionChanged += DgvIngredients_SelectionChanged;
            dgvIngredients.CellFormatting += DgvIngredients_CellFormatting;

            var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0), BackColor = Color.Transparent };
            gridWrap.Controls.Add(dgvIngredients);

            leftCard.Controls.Add(gridWrap);
            leftCard.Controls.Add(lblForecastSummary);
            leftCard.Controls.Add(filterBar);

            // RIGHT: 2 Card xếp dọc (Lập phiếu kho kèm đơn giá + CRUD Nguyên liệu kèm NCC & Giá nhập)
            var rightStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 2,
                ColumnCount = 1,
                BackColor = Color.Transparent
            };
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));

            // Card 1: Lập Phiếu Nhập / Xuất nhanh (kèm Đơn giá nhập & Gợi ý nhập thông minh)
            var pnlSlip = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            pnlSlip.Controls.Add(new Label
            {
                Text = "LẬP PHIẾU NHẬP / XUẤT KHO NHANH",
                Font = CafeTheme.FontSubHeading(10.0f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(14, 10),
                AutoSize = true
            });

            lblSlipSelectedIng = new Label
            {
                Text = "Nguyên liệu: (Chọn ở bảng bên trái)",
                Font = CafeTheme.FontBodyBold(9.0f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(14, 34),
                Size = new Size(340, 20),
                AutoEllipsis = true
            };
            pnlSlip.Controls.Add(lblSlipSelectedIng);

            radNhap = new RadioButton { Text = "Nhập kho (+)", Checked = true, Location = new Point(14, 58), AutoSize = true, Font = CafeTheme.FontBodyBold(9.0f), ForeColor = CafeTheme.SuccessGreen };
            radXuat = new RadioButton { Text = "Xuất kho (-)", Location = new Point(130, 58), AutoSize = true, Font = CafeTheme.FontBodyBold(9.0f), ForeColor = CafeTheme.DangerRed };

            btnApplySuggested = new RoundedButton
            {
                Text = "Điền SL gợi ý",
                Location = new Point(242, 54),
                Size = new Size(106, 28),
                BorderRadius = 7,
                NormalColor = CafeTheme.SoftWarningBg,
                HoverColor = CafeTheme.SoftWarningBorder,
                ForeColor = CafeTheme.SoftWarningText,
                BorderColor = CafeTheme.SoftWarningBorder,
                BorderThickness = 1f,
                Font = CafeTheme.FontSmall(8.1f),
                Enabled = false
            };
            btnApplySuggested.Click += (s, e) => ApplySuggestedRestockToSlip();
            pnlSlip.Controls.AddRange(new Control[] { radNhap, radXuat, btnApplySuggested });

            pnlSlip.Controls.Add(AdminUiHelper.CreateFieldLabel("Số lượng *", 14, 88));
            txtSlipQty = new ModernTextBox { Location = new Point(14, 108), Size = new Size(116, 36), Placeholder = "VD: 500" };
            txtSlipQty.ValueChanged += (s, e) => UpdateSlipTotalPreview();

            pnlSlip.Controls.Add(AdminUiHelper.CreateFieldLabel("Đơn giá nhập (đ)", 138, 88));
            txtSlipPrice = new ModernTextBox { Location = new Point(138, 108), Size = new Size(106, 36), Placeholder = "đ/ĐVT" };
            txtSlipPrice.ValueChanged += (s, e) => UpdateSlipTotalPreview();

            pnlSlip.Controls.Add(AdminUiHelper.CreateFieldLabel("Ghi chú", 252, 88));
            txtSlipNote = new ModernTextBox { Location = new Point(252, 108), Size = new Size(102, 36), Placeholder = "Nhập NCC..." };

            lblSlipTotal = new Label
            {
                Text = "Thành tiền dự kiến: 0 đ",
                Font = CafeTheme.FontBodyBold(8.6f),
                ForeColor = CafeTheme.InfoBlue,
                Location = new Point(14, 150),
                Size = new Size(340, 18)
            };

            var btnCreateSlip = new RoundedButton
            {
                Text = "XÁC NHẬN LẬP PHIẾU KHO",
                Location = new Point(14, 174),
                Size = new Size(340, 38),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnCreateSlip.Click += async (s, e) => await CreateSlipAsync();

            pnlSlip.Controls.AddRange(new Control[] { txtSlipQty, txtSlipPrice, txtSlipNote, lblSlipTotal, btnCreateSlip });

            // Card 2: Thêm / Sửa Nguyên liệu (kèm Nhà cung cấp & Đơn giá nhập)
            var pnlIngCrud = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };
            pnlIngCrud.Controls.Add(new Label
            {
                Text = "THÔNG TIN NGUYÊN LIỆU & GIÁ VỐN",
                Font = CafeTheme.FontSubHeading(10.0f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(14, 10),
                AutoSize = true
            });

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên nguyên liệu *", 14, 36));
            txtIngName = new ModernTextBox { Location = new Point(14, 56), Size = new Size(220, 36), Placeholder = "VD: Hạt Arabica" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("ĐVT *", 242, 36));
            txtIngUnit = new ModernTextBox { Location = new Point(242, 56), Size = new Size(112, 36), Placeholder = "g / ml / cái" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Tồn kho", 14, 98));
            txtIngStock = new ModernTextBox { Location = new Point(14, 118), Size = new Size(106, 36), Placeholder = "0" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Tối thiểu *", 128, 98));
            txtIngMin = new ModernTextBox { Location = new Point(128, 118), Size = new Size(106, 36), Placeholder = "200" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Đơn giá (đ)", 242, 98));
            txtIngPrice = new ModernTextBox { Location = new Point(242, 118), Size = new Size(112, 36), Placeholder = "VD: 240" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Nhà cung cấp", 14, 160));
            txtIngSupplier = new ModernTextBox { Location = new Point(14, 180), Size = new Size(340, 36), Placeholder = "VD: Cà phê Cầu Đất Farm..." };

            var btnAddIng = new RoundedButton { Text = "Thêm NL", Location = new Point(14, 226), Size = new Size(108, 34), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAddIng.Click += async (s, e) => await SaveIngredientAsync(isNew: true);

            var btnEditIng = new RoundedButton { Text = "Lưu sửa", Location = new Point(130, 226), Size = new Size(108, 34), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnEditIng.Click += async (s, e) => await SaveIngredientAsync(isNew: false);

            var btnDelIng = new RoundedButton { Text = "Xóa NL", Location = new Point(246, 226), Size = new Size(108, 34), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
            btnDelIng.Click += async (s, e) => await DeleteIngredientAsync();

            var btnClearIng = new RoundedButton
            {
                Text = "Làm mới form",
                Location = new Point(14, 266),
                Size = new Size(340, 32),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClearIng.Click += (s, e) => ClearIngredientForm();

            pnlIngCrud.Controls.AddRange(new Control[]
            {
                txtIngName, txtIngUnit, txtIngStock, txtIngMin, txtIngPrice, txtIngSupplier,
                btnAddIng, btnEditIng, btnDelIng, btnClearIng
            });

            rightStack.Controls.Add(pnlSlip, 0, 0);
            rightStack.Controls.Add(pnlIngCrud, 0, 1);

            root.Controls.Add(leftCard, 0, 0);
            root.Controls.Add(rightStack, 1, 0);
            return root;
        }

        private Panel BuildSlipsTab()
        {
            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var bar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.Transparent };
            bar.Controls.Add(AdminUiHelper.CreateFieldLabel("Lọc loại phiếu:", 0, 11));
            cboSlipTypeFilter = AdminUiHelper.CreateStyledComboBox(115, 7, 170);
            cboSlipTypeFilter.Items.AddRange(new object[] { "Tất cả", "Nhap", "Xuat" });
            cboSlipTypeFilter.SelectedIndex = 0;
            cboSlipTypeFilter.SelectedIndexChanged += async (s, e) => await LoadSlipsAsync();

            var btnReloadSlips = new RoundedButton
            {
                Text = "Tải lại lịch sử",
                Location = new Point(300, 4),
                Size = new Size(130, 36),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover
            };
            btnReloadSlips.Click += async (s, e) => await LoadSlipsAsync();
            bar.Controls.AddRange(new Control[] { cboSlipTypeFilter, btnReloadSlips });

            dgvSlips = AdminUiHelper.CreateFlatGrid();
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaPhieu", HeaderText = "Mã phiếu", FillWeight = 9 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "NgayLap", HeaderText = "Thời gian lập", FillWeight = 16 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "LoaiPhieu", HeaderText = "Loại", FillWeight = 10 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNL", HeaderText = "Nguyên liệu", FillWeight = 20 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuong", HeaderText = "Số lượng", FillWeight = 12 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonGiaNhap", HeaderText = "Đơn giá", FillWeight = 11 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "ThanhTien", HeaderText = "Thành tiền", FillWeight = 13 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNV", HeaderText = "Nhân viên", FillWeight = 14 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "GhiChu", HeaderText = "Ghi chú", FillWeight = 18 });
            dgvSlips.CellFormatting += DgvSlips_CellFormatting;

            var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            gridWrap.Controls.Add(dgvSlips);

            card.Controls.Add(gridWrap);
            card.Controls.Add(bar);
            return card;
        }

        private void SwitchTab(bool showStock)
        {
            pnlTabStock.Visible = showStock;
            pnlTabSlips.Visible = !showStock;
            AdminUiHelper.SetTabButtonState(btnTabStock, showStock);
            AdminUiHelper.SetTabButtonState(btnTabSlips, !showStock);
        }

        private async Task LoadAllAsync()
        {
            await LoadIngredientsAsync();
            await LoadSlipsAsync();
        }

        private async Task LoadIngredientsAsync()
        {
            string kw = Uri.EscapeDataString(txtSearch.Value.Trim());
            bool lowOnly = chkLowOnly.Checked;
            var res = await ApiService.GetAsync<List<IngredientDto>>($"api/admin/inventory/ingredients?keyword={kw}&onlyLowStock={lowOnly}");
            if (IsDisposed || !res.Success || res.Data == null) return;

            _ingredients = res.Data;
            int urgentCount = _ingredients.Count(x => x.MucDoKhanCap == "KhanCap");
            int warnCount = _ingredients.Count(x => x.MucDoKhanCap == "CanhBao");
            decimal totalStockVal = _ingredients.Sum(x => x.GiaTriTonKho);
            decimal totalRestockCost = _ingredients.Sum(x => x.ChiPhiNhapDuKien);

            lblLowCount.Text = $"Khẩn cấp: {urgentCount} • Cảnh báo: {warnCount}";
            lblForecastSummary.Text = $"Tổng giá trị tồn kho: {totalStockVal:N0} đ  •  Ước tính chi phí nhập bổ sung (7 ngày): {totalRestockCost:N0} đ";

            _suppressSelection = true;
            try
            {
                dgvIngredients.Rows.Clear();
                foreach (var nl in _ingredients)
                {
                    string dailyStr = nl.TieuThuBinhQuanNgay > 0m ? $"{nl.TieuThuBinhQuanNgay:0.##} {nl.DonViTinh}/ng" : "0";
                    string suggestStr = nl.GoiYNhapThem > 0m ? $"+{nl.GoiYNhapThem:0.##} {nl.DonViTinh}" : "-";

                    int rowIdx = dgvIngredients.Rows.Add(
                        nl.MaNL,
                        nl.TenNL,
                        nl.DonViTinh,
                        nl.SoLuongTon.ToString("0.##"),
                        $"{nl.DonGiaNhap:N0} đ",
                        dailyStr,
                        nl.NhanDuBao,
                        suggestStr);

                    var row = dgvIngredients.Rows[rowIdx];
                    row.Tag = nl;

                    if (nl.MucDoKhanCap == "KhanCap")
                    {
                        row.DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
                        row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(252, 195, 195);
                    }
                    else if (nl.MucDoKhanCap == "CanhBao")
                    {
                        row.DefaultCellStyle.BackColor = Color.FromArgb(254, 243, 199);
                        row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(253, 230, 138);
                    }
                }
            }
            finally { _suppressSelection = false; }
        }

        private async Task LoadSlipsAsync()
        {
            string selected = cboSlipTypeFilter.SelectedItem?.ToString() ?? "Tất cả";
            string query = selected is "Nhap" or "Xuat" ? $"?loaiPhieu={selected}" : string.Empty;
            var res = await ApiService.GetAsync<List<StockSlipDto>>($"api/admin/inventory/slips{query}");
            if (IsDisposed || !res.Success || res.Data == null) return;

            _slips = res.Data;
            dgvSlips.Rows.Clear();
            foreach (var s in _slips)
            {
                dgvSlips.Rows.Add(
                    $"#{s.MaPhieu}",
                    s.NgayLap.ToString("dd/MM/yyyy HH:mm"),
                    s.LoaiPhieu == "Nhap" ? "Nhập kho" : "Xuất kho",
                    s.TenNL,
                    $"{s.SoLuong:0.##} {s.DonViTinh}",
                    $"{s.DonGiaNhap:N0} đ",
                    $"{s.ThanhTien:N0} đ",
                    s.TenNV,
                    s.GhiChu ?? string.Empty);
            }
        }

        private void DgvIngredients_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelection || dgvIngredients.SelectedRows.Count == 0) return;
            int maNL = Convert.ToInt32(dgvIngredients.SelectedRows[0].Cells["MaNL"].Value);
            var nl = _ingredients.FirstOrDefault(x => x.MaNL == maNL);
            if (nl == null) return;

            _selectedIngId = nl.MaNL;
            lblSlipSelectedIng.Text = $"{nl.TenNL} — Còn {nl.SoLuongTon:0.##} {nl.DonViTinh} ({nl.NhanDuBao})";
            txtSlipPrice.Value = nl.DonGiaNhap.ToString("0.##", CultureInfo.InvariantCulture);
            btnApplySuggested.Enabled = nl.GoiYNhapThem > 0m;
            btnApplySuggested.Text = nl.GoiYNhapThem > 0m ? $"Gợi ý +{nl.GoiYNhapThem:0.##}" : "Đủ tồn kho";

            txtIngName.Value = nl.TenNL;
            txtIngUnit.Value = nl.DonViTinh;
            txtIngStock.Value = nl.SoLuongTon.ToString("0.##", CultureInfo.InvariantCulture);
            txtIngMin.Value = nl.MucToiThieu.ToString("0.##", CultureInfo.InvariantCulture);
            txtIngPrice.Value = nl.DonGiaNhap.ToString("0.##", CultureInfo.InvariantCulture);
            txtIngSupplier.Value = nl.NhaCungCap ?? string.Empty;
            UpdateSlipTotalPreview();
        }

        private void ApplySuggestedRestockToSlip()
        {
            if (!_selectedIngId.HasValue) return;
            var nl = _ingredients.FirstOrDefault(x => x.MaNL == _selectedIngId.Value);
            if (nl == null || nl.GoiYNhapThem <= 0m) return;

            radNhap.Checked = true;
            txtSlipQty.Value = nl.GoiYNhapThem.ToString("0.##", CultureInfo.InvariantCulture);
            txtSlipPrice.Value = nl.DonGiaNhap.ToString("0.##", CultureInfo.InvariantCulture);
            txtSlipNote.Value = string.IsNullOrWhiteSpace(nl.NhaCungCap)
                ? "Nhập bổ sung theo dự báo 7 ngày"
                : $"Nhập {nl.NhaCungCap} (dự báo 7N)";
            UpdateSlipTotalPreview();
        }

        private void UpdateSlipTotalPreview()
        {
            bool hasQty = AdminUiHelper.ParseQuantity(txtSlipQty.Value, out decimal qty) && qty > 0m;
            bool hasPrice = AdminUiHelper.ParseQuantity(txtSlipPrice.Value, out decimal price) && price >= 0m;
            if (!hasQty || !hasPrice)
            {
                lblSlipTotal.Text = "Thành tiền dự kiến: 0 đ";
                return;
            }
            decimal total = Math.Round(qty * price, 0, MidpointRounding.AwayFromZero);
            lblSlipTotal.Text = $"Thành tiền dự kiến: {total:N0} đ ({qty:0.##} × {price:N0} đ)";
        }

        private void DgvIngredients_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            string colName = dgvIngredients.Columns[e.ColumnIndex].Name;
            if (colName != "ConLai" && colName != "GoiYNhap") return;
            if (dgvIngredients.Rows[e.RowIndex].Tag is not IngredientDto nl) return;

            if (colName == "ConLai")
            {
                e.CellStyle!.ForeColor = nl.MucDoKhanCap switch
                {
                    "KhanCap" => CafeTheme.DangerRed,
                    "CanhBao" => CafeTheme.WarningAmber,
                    "ChuY" => CafeTheme.InfoBlue,
                    _ => CafeTheme.SuccessGreen
                };
                e.CellStyle.Font = CafeTheme.FontBodyBold(8.9f);
            }
            else if (colName == "GoiYNhap" && nl.GoiYNhapThem > 0m)
            {
                e.CellStyle!.ForeColor = CafeTheme.CoffeePrimary;
                e.CellStyle.Font = CafeTheme.FontBodyBold(8.9f);
            }
        }

        private void DgvSlips_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvSlips.Columns[e.ColumnIndex].Name != "LoaiPhieu" || e.Value == null) return;
            bool isNhap = e.Value.ToString()!.Contains("Nhập");
            e.CellStyle!.ForeColor = isNhap ? CafeTheme.SuccessGreen : CafeTheme.DangerRed;
            e.CellStyle.Font = CafeTheme.FontBodyBold(9.2f);
        }

        private void ClearIngredientForm()
        {
            _selectedIngId = null;
            lblSlipSelectedIng.Text = "Nguyên liệu: (Chọn ở bảng bên trái)";
            btnApplySuggested.Enabled = false;
            btnApplySuggested.Text = "Điền SL gợi ý";
            txtIngName.ClearValue();
            txtIngUnit.ClearValue();
            txtIngStock.ClearValue();
            txtIngMin.ClearValue();
            txtIngPrice.ClearValue();
            txtIngSupplier.ClearValue();
            dgvIngredients.ClearSelection();
        }

        private async Task CreateSlipAsync()
        {
            if (!_selectedIngId.HasValue)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn nguyên liệu ở bảng bên trái để lập phiếu.", "Chưa chọn nguyên liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!AdminUiHelper.ParseQuantity(txtSlipQty.Value, out decimal qty) || qty <= 0)
            {
                MessageBox.Show(FindForm(), "Số lượng nhập/xuất phải lớn hơn 0.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            decimal? unitPrice = null;
            if (!string.IsNullOrWhiteSpace(txtSlipPrice.Value))
            {
                if (!AdminUiHelper.ParseQuantity(txtSlipPrice.Value, out decimal parsedPrice) || parsedPrice < 0)
                {
                    MessageBox.Show(FindForm(), "Đơn giá nhập không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                unitPrice = parsedPrice;
            }

            var req = new CreateStockSlipRequest
            {
                MaNL = _selectedIngId.Value,
                LoaiPhieu = radNhap.Checked ? "Nhap" : "Xuat",
                SoLuong = qty,
                DonGiaNhap = unitPrice,
                GhiChu = string.IsNullOrWhiteSpace(txtSlipNote.Value) ? null : txtSlipNote.Value.Trim(),
                MaNV = AppSession.CurrentUser?.UserId ?? 1
            };

            var res = await ApiService.PostAsync<CreateStockSlipRequest, StockSlipDto>("api/admin/inventory/slips", req);
            if (!res.Success)
            {
                NotificationService.Push("Không thể lập phiếu kho", res.Message, NotificationKind.Warning, "inventory");
                return;
            }

            txtSlipQty.ClearValue();
            txtSlipNote.ClearValue();
            UpdateSlipTotalPreview();
            NotificationService.Push("Lập phiếu kho thành công", res.Message, NotificationKind.Success, "inventory");
            await LoadAllAsync();
        }

        private async Task SaveIngredientAsync(bool isNew)
        {
            if (!isNew && !_selectedIngId.HasValue)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn nguyên liệu cần cập nhật.", "Chưa chọn nguyên liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string rawStock = string.IsNullOrWhiteSpace(txtIngStock.Value) ? "0" : txtIngStock.Value;
            if (!AdminUiHelper.ParseQuantity(rawStock, out decimal stock) || stock < 0)
            {
                MessageBox.Show(FindForm(), "Số lượng tồn không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!AdminUiHelper.ParseQuantity(txtIngMin.Value, out decimal min) || min < 0)
            {
                MessageBox.Show(FindForm(), "Mức tối thiểu không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string rawPrice = string.IsNullOrWhiteSpace(txtIngPrice.Value) ? "0" : txtIngPrice.Value;
            if (!AdminUiHelper.ParseQuantity(rawPrice, out decimal price) || price < 0)
            {
                MessageBox.Show(FindForm(), "Đơn giá nhập không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertIngredientRequest
            {
                TenNL = txtIngName.Value.Trim(),
                DonViTinh = txtIngUnit.Value.Trim(),
                SoLuongTon = stock,
                MucToiThieu = min,
                DonGiaNhap = price,
                NhaCungCap = string.IsNullOrWhiteSpace(txtIngSupplier.Value) ? null : txtIngSupplier.Value.Trim()
            };

            var res = isNew
                ? await ApiService.PostAsync<UpsertIngredientRequest, IngredientDto>("api/admin/inventory/ingredients", req)
                : await ApiService.PutAsync<UpsertIngredientRequest, IngredientDto>($"api/admin/inventory/ingredients/{_selectedIngId!.Value}", req);

            if (!res.Success)
            {
                NotificationService.Push("Lỗi nguyên liệu", res.Message, NotificationKind.Warning, "inventory");
                return;
            }

            NotificationService.Push("Cập nhật nguyên liệu", res.Message, NotificationKind.Success, "inventory");
            ClearIngredientForm();
            await LoadIngredientsAsync();
        }

        private async Task DeleteIngredientAsync()
        {
            if (!_selectedIngId.HasValue) return;
            if (MessageBox.Show(FindForm(), "Xóa nguyên liệu này?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var res = await ApiService.DeleteAsync<bool>($"api/admin/inventory/ingredients/{_selectedIngId.Value}");
            if (!res.Success)
            {
                NotificationService.Push("Không thể xóa nguyên liệu", res.Message, NotificationKind.Warning, "inventory");
                return;
            }

            NotificationService.Push("Đã xóa nguyên liệu", res.Message, NotificationKind.Success, "inventory");
            ClearIngredientForm();
            await LoadIngredientsAsync();
        }
    }
}
