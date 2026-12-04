using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Globalization;
using System.Text.Json;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminInventory : UserControl, IAdminRefreshable
    {
        private RoundedButton btnTabStock = null!, btnTabSlips = null!;
        private Panel pnlTabStock = null!, pnlTabSlips = null!;

        // Tab 1: Tồn kho & Phiếu nhanh
        private ModernTextBox txtSearch = null!;
        private CheckBox chkLowOnly = null!;
        private Label lblLowCount = null!;
        private DataGridView dgvIngredients = null!;

        private Label lblSlipSelectedIng = null!;
        private RadioButton radNhap = null!, radXuat = null!;
        private ModernTextBox txtSlipQty = null!, txtSlipNote = null!;

        private ModernTextBox txtIngName = null!, txtIngUnit = null!, txtIngStock = null!, txtIngMin = null!;

        // Tab 2: Lịch sử phiếu kho
        private ComboBox cboSlipTypeFilter = null!;
        private DataGridView dgvSlips = null!;

        private List<IngredientDto> _ingredients = new();
        private List<StockSlipDto> _slips = new();
        private int? _selectedIngId;
        private bool _suppressSelection;

        private bool _isLoading;

        public UcAdminInventory()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadAllAsync();
            SignalRService.OnLowStockWarning += HandleLowStockSignal;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusSignal;
            Disposed += (s, e) =>
            {
                SignalRService.OnLowStockWarning -= HandleLowStockSignal;
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusSignal;
            };
        }

        public Task RefreshDataAsync() => LoadAllAsync();

        private void HandleLowStockSignal(JsonElement _)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () => await LoadIngredientsAsync());
        }

        private void HandleOrderStatusSignal(OrderStatusChangedEvent evt)
        {
            // Khi đơn được duyệt (trừ kho) hoặc hủy sau duyệt (hoàn kho) thì đồng bộ lại tồn kho
            if (evt.TrangThaiDon != OrderStatus.DangPhaChe && evt.TrangThaiDon != OrderStatus.DaHuy) return;
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () => await LoadIngredientsAsync());
        }

        private void BuildUI()
        {
            SuspendLayout();
            Size = new Size(1060, 680);
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ KHO NGUYÊN LIỆU & PHIẾU KHO",
                "UC17 • Cảnh báo tồn tối thiểu, Phiếu Nhập/Xuất & Lịch sử kho",
                maxSubtitleWidth: 560);

            btnTabStock = AdminUiHelper.CreateTabButton("1. Tồn kho & Nhập/Xuất", true);
            btnTabStock.Location = new Point(606, 16);
            btnTabStock.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnTabStock.Click += (s, e) => SwitchTab(true);

            btnTabSlips = AdminUiHelper.CreateTabButton("2. Lịch sử phiếu kho", false);
            btnTabSlips.Location = new Point(828, 16);
            btnTabSlips.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnTabSlips.Click += (s, e) => SwitchTab(false);

            header.Controls.Add(btnTabStock);
            header.Controls.Add(btnTabSlips);

            var host = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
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
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));

            // LEFT: Bảng nguyên liệu
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var filterBar = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.Transparent };
            txtSearch = new ModernTextBox
            {
                Location = new Point(0, 4),
                Size = new Size(175, 38),
                Placeholder = "Tìm nguyên liệu..."
            };
            txtSearch.ValueChanged += async (s, e) => await LoadIngredientsAsync();

            chkLowOnly = new CheckBox
            {
                Text = "Chỉ sắp hết",
                Location = new Point(184, 12),
                AutoSize = true,
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.DangerRed
            };
            chkLowOnly.CheckedChanged += async (s, e) => await LoadIngredientsAsync();

            lblLowCount = new Label
            {
                Text = "Tồn thấp: 0",
                Location = new Point(288, 13),
                AutoSize = true,
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = CafeTheme.DangerRed
            };

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Dock = DockStyle.Right,
                Width = 94,
                Margin = new Padding(0, 4, 0, 8),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await LoadAllAsync();

            var btnRefreshHost = new Panel { Dock = DockStyle.Right, Width = 96, Padding = new Padding(0, 4, 0, 8), BackColor = Color.Transparent };
            btnRefresh.Dock = DockStyle.Fill;
            btnRefreshHost.Controls.Add(btnRefresh);

            filterBar.Controls.AddRange(new Control[] { txtSearch, chkLowOnly, lblLowCount, btnRefreshHost });

            dgvIngredients = AdminUiHelper.CreateFlatGrid();
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNL", HeaderText = "Mã", FillWeight = 10 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNL", HeaderText = "Tên nguyên liệu", FillWeight = 32 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonViTinh", HeaderText = "ĐVT", FillWeight = 12 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuongTon", HeaderText = "Tồn kho", FillWeight = 16 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "MucToiThieu", HeaderText = "Tối thiểu", FillWeight = 16 });
            dgvIngredients.Columns.Add(new DataGridViewTextBoxColumn { Name = "TrangThai", HeaderText = "Cảnh báo", FillWeight = 22 });
            dgvIngredients.SelectionChanged += DgvIngredients_SelectionChanged;
            dgvIngredients.CellFormatting += DgvIngredients_CellFormatting;

            var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0), BackColor = Color.Transparent };
            gridWrap.Controls.Add(dgvIngredients);

            leftCard.Controls.Add(gridWrap);
            leftCard.Controls.Add(filterBar);

            // RIGHT: 2 Card xếp dọc (Lập phiếu kho + CRUD Nguyên liệu)
            var rightStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 2,
                ColumnCount = 1,
                BackColor = Color.Transparent
            };
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));

            // Card 1: Lập Phiếu Nhập / Xuất nhanh
            var pnlSlip = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            pnlSlip.Controls.Add(new Label
            {
                Text = "LẬP PHIẾU NHẬP / XUẤT KHO NHANH",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(16, 12),
                AutoSize = true
            });

            lblSlipSelectedIng = new Label
            {
                Text = "Nguyên liệu: (Chọn ở bảng bên trái)",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, 40),
                Size = new Size(340, 22)
            };
            pnlSlip.Controls.Add(lblSlipSelectedIng);

            radNhap = new RadioButton { Text = "Nhập kho (+)", Checked = true, Location = new Point(16, 68), AutoSize = true, Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.SuccessGreen };
            radXuat = new RadioButton { Text = "Xuất kho (-)", Location = new Point(155, 68), AutoSize = true, Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.DangerRed };
            pnlSlip.Controls.AddRange(new Control[] { radNhap, radXuat });

            pnlSlip.Controls.Add(AdminUiHelper.CreateFieldLabel("Số lượng *", 16, 98));
            txtSlipQty = new ModernTextBox { Location = new Point(16, 120), Size = new Size(140, 38), Placeholder = "VD: 500" };

            pnlSlip.Controls.Add(AdminUiHelper.CreateFieldLabel("Ghi chú", 166, 98));
            txtSlipNote = new ModernTextBox { Location = new Point(166, 120), Size = new Size(185, 38), Placeholder = "Nhập hàng nhà CC..." };

            var btnCreateSlip = new RoundedButton
            {
                Text = "XÁC NHẬN LẬP PHIẾU KHO",
                Location = new Point(16, 170),
                Size = new Size(335, 40),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnCreateSlip.Click += async (s, e) => await CreateSlipAsync();

            pnlSlip.Controls.AddRange(new Control[] { txtSlipQty, txtSlipNote, btnCreateSlip });

            // Card 2: Thêm / Sửa Nguyên liệu
            var pnlIngCrud = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };
            pnlIngCrud.Controls.Add(new Label
            {
                Text = "THÔNG TIN NGUYÊN LIỆU",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(16, 12),
                AutoSize = true
            });

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên nguyên liệu *", 16, 42));
            txtIngName = new ModernTextBox { Location = new Point(16, 64), Size = new Size(215, 38), Placeholder = "VD: Hạt Arabica" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("ĐVT *", 240, 42));
            txtIngUnit = new ModernTextBox { Location = new Point(240, 64), Size = new Size(110, 38), Placeholder = "g / ml / cái" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Số lượng tồn", 16, 110));
            txtIngStock = new ModernTextBox { Location = new Point(16, 132), Size = new Size(162, 38), Placeholder = "0" };

            pnlIngCrud.Controls.Add(AdminUiHelper.CreateFieldLabel("Mức tối thiểu *", 188, 110));
            txtIngMin = new ModernTextBox { Location = new Point(188, 132), Size = new Size(162, 38), Placeholder = "200" };

            var btnAddIng = new RoundedButton { Text = "Thêm NL", Location = new Point(16, 184), Size = new Size(106, 36), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAddIng.Click += async (s, e) => await SaveIngredientAsync(isNew: true);

            var btnEditIng = new RoundedButton { Text = "Lưu sửa", Location = new Point(130, 184), Size = new Size(106, 36), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnEditIng.Click += async (s, e) => await SaveIngredientAsync(isNew: false);

            var btnDelIng = new RoundedButton { Text = "Xóa NL", Location = new Point(244, 184), Size = new Size(106, 36), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
            btnDelIng.Click += async (s, e) => await DeleteIngredientAsync();

            var btnClearIng = new RoundedButton
            {
                Text = "Làm mới form",
                Location = new Point(16, 228),
                Size = new Size(334, 34),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClearIng.Click += (s, e) => ClearIngredientForm();

            pnlIngCrud.Controls.AddRange(new Control[] { txtIngName, txtIngUnit, txtIngStock, txtIngMin, btnAddIng, btnEditIng, btnDelIng, btnClearIng });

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
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaPhieu", HeaderText = "Mã phiếu", FillWeight = 10 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "NgayLap", HeaderText = "Thời gian lập", FillWeight = 20 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "LoaiPhieu", HeaderText = "Loại", FillWeight = 12 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNL", HeaderText = "Nguyên liệu", FillWeight = 24 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuong", HeaderText = "Số lượng", FillWeight = 16 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNV", HeaderText = "Nhân viên", FillWeight = 18 });
            dgvSlips.Columns.Add(new DataGridViewTextBoxColumn { Name = "GhiChu", HeaderText = "Ghi chú", FillWeight = 24 });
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
            if (_isLoading) return;
            _isLoading = true;
            try
            {
                await LoadIngredientsAsync();
                await LoadSlipsAsync();
            }
            finally
            {
                _isLoading = false;
            }
        }

        private async Task LoadIngredientsAsync()
        {
            string kw = Uri.EscapeDataString(txtSearch.Value.Trim());
            bool lowOnly = chkLowOnly.Checked;
            var res = await ApiService.GetAsync<List<IngredientDto>>($"api/admin/inventory/ingredients?keyword={kw}&onlyLowStock={lowOnly}");
            if (!res.Success || res.Data == null) return;

            _ingredients = res.Data;
            int lowCount = _ingredients.Count(x => x.IsLowStock);
            lblLowCount.Text = $"Tồn thấp: {lowCount}";

            int? prevSelected = _selectedIngId;
            int? restoreRowIdx = null;

            _suppressSelection = true;
            try
            {
                dgvIngredients.Rows.Clear();
                foreach (var nl in _ingredients)
                {
                    int rowIdx = dgvIngredients.Rows.Add(
                        nl.MaNL,
                        nl.TenNL,
                        nl.DonViTinh,
                        nl.SoLuongTon.ToString("0.##"),
                        nl.MucToiThieu.ToString("0.##"),
                        nl.IsLowStock ? "Sắp hết (< ngưỡng)" : "Ổn định");

                    if (nl.IsLowStock)
                    {
                        var row = dgvIngredients.Rows[rowIdx];
                        row.DefaultCellStyle.BackColor = Color.FromArgb(254, 226, 226);
                        row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(252, 195, 195);
                    }

                    if (prevSelected.HasValue && nl.MaNL == prevSelected.Value)
                    {
                        restoreRowIdx = rowIdx;
                    }
                }
            }
            finally { _suppressSelection = false; }

            if (restoreRowIdx.HasValue && restoreRowIdx.Value < dgvIngredients.Rows.Count)
            {
                dgvIngredients.Rows[restoreRowIdx.Value].Selected = true;
                DgvIngredients_SelectionChanged(null, EventArgs.Empty);
            }
        }

        private async Task LoadSlipsAsync()
        {
            string selected = cboSlipTypeFilter.SelectedItem?.ToString() ?? "Tất cả";
            string query = selected is "Nhap" or "Xuat" ? $"?loaiPhieu={selected}" : string.Empty;
            var res = await ApiService.GetAsync<List<StockSlipDto>>($"api/admin/inventory/slips{query}");
            if (!res.Success || res.Data == null) return;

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
            lblSlipSelectedIng.Text = $"Nguyên liệu: {nl.TenNL} (Còn {nl.SoLuongTon:0.##} {nl.DonViTinh})";
            txtIngName.Value = nl.TenNL;
            txtIngUnit.Value = nl.DonViTinh;
            txtIngStock.Value = nl.SoLuongTon.ToString("0.##", CultureInfo.InvariantCulture);
            txtIngMin.Value = nl.MucToiThieu.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private void DgvIngredients_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvIngredients.Columns[e.ColumnIndex].Name != "TrangThai" || e.Value == null) return;
            bool low = e.Value.ToString()!.Contains("Sắp hết");
            e.CellStyle!.ForeColor = low ? CafeTheme.DangerRed : CafeTheme.SuccessGreen;
            e.CellStyle.Font = CafeTheme.FontBodyBold(9.2f);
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
            txtIngName.ClearValue();
            txtIngUnit.ClearValue();
            txtIngStock.ClearValue();
            txtIngMin.ClearValue();
            dgvIngredients.ClearSelection();
        }

        private async Task CreateSlipAsync()
        {
            if (!_selectedIngId.HasValue)
            {
                MessageBox.Show("Vui lòng chọn nguyên liệu ở bảng bên trái để lập phiếu.", "Chưa chọn nguyên liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtSlipQty.Value.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal qty) || qty <= 0)
            {
                MessageBox.Show("Số lượng nhập/xuất phải lớn hơn 0.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new CreateStockSlipRequest
            {
                MaNL = _selectedIngId.Value,
                LoaiPhieu = radNhap.Checked ? "Nhap" : "Xuat",
                SoLuong = qty,
                GhiChu = string.IsNullOrWhiteSpace(txtSlipNote.Value) ? null : txtSlipNote.Value.Trim(),
                MaNV = AppSession.CurrentUser?.UserId ?? 1
            };

            var res = await ApiService.PostAsync<CreateStockSlipRequest, StockSlipDto>("api/admin/inventory/slips", req);
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Không thể lập phiếu kho", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            txtSlipQty.ClearValue();
            txtSlipNote.ClearValue();
            MessageBox.Show(res.Message, "Lập phiếu thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await LoadAllAsync();
        }

        private async Task SaveIngredientAsync(bool isNew)
        {
            if (!isNew && !_selectedIngId.HasValue)
            {
                MessageBox.Show("Vui lòng chọn nguyên liệu cần cập nhật.", "Chưa chọn nguyên liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(string.IsNullOrWhiteSpace(txtIngStock.Value) ? "0" : txtIngStock.Value.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal stock) || stock < 0)
            {
                MessageBox.Show("Số lượng tồn không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtIngMin.Value.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal min) || min < 0)
            {
                MessageBox.Show("Mức tối thiểu không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertIngredientRequest
            {
                TenNL = txtIngName.Value.Trim(),
                DonViTinh = txtIngUnit.Value.Trim(),
                SoLuongTon = stock,
                MucToiThieu = min
            };

            var res = isNew
                ? await ApiService.PostAsync<UpsertIngredientRequest, IngredientDto>("api/admin/inventory/ingredients", req)
                : await ApiService.PutAsync<UpsertIngredientRequest, IngredientDto>($"api/admin/inventory/ingredients/{_selectedIngId!.Value}", req);

            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Lỗi nguyên liệu", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearIngredientForm();
            await LoadIngredientsAsync();
        }

        private async Task DeleteIngredientAsync()
        {
            if (!_selectedIngId.HasValue) return;
            if (MessageBox.Show("Xóa nguyên liệu này?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var res = await ApiService.DeleteAsync<bool>($"api/admin/inventory/ingredients/{_selectedIngId.Value}");
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Không thể xóa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearIngredientForm();
            await LoadIngredientsAsync();
        }
    }
}

