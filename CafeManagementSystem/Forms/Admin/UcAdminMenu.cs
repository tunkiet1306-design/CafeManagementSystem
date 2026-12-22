using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Globalization;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminMenu : UserControl
    {
        private RoundedButton btnTabItems = null!, btnTabRecipes = null!;
        private Panel pnlTabItems = null!, pnlTabRecipes = null!;

        // Tab 1: Món ăn & Danh mục
        private ModernTextBox txtSearchItem = null!;
        private ComboBox cboFilterCat = null!;
        private DataGridView dgvItems = null!;
        private Label lblItemFormTitle = null!, lblItemImagePreviewStatus = null!;
        private ModernTextBox txtItemName = null!, txtItemPrice = null!, txtItemImage = null!;
        private PictureBox picItemImagePreview = null!;
        private CancellationTokenSource? _itemImagePreviewLoadCts;
        private ComboBox cboItemCat = null!, cboItemStatus = null!;
        private ModernTextBox txtCatName = null!;
        private ComboBox cboCatManage = null!;

        // Tab 2: Công thức & Topping
        private ComboBox cboRecipeDish = null!;
        private DataGridView dgvDishRecipe = null!;
        private ComboBox cboDishIng = null!;
        private ModernTextBox txtDishIngQty = null!;

        private DataGridView dgvToppings = null!;
        private ModernTextBox txtToppingName = null!, txtToppingPrice = null!;
        private FlowLayoutPanel flpToppingCats = null!;
        private readonly List<(CheckBox Check, int MaDM)> _toppingCatChecks = new();
        private DataGridView dgvToppingRecipe = null!;
        private ComboBox cboTopIng = null!;
        private ModernTextBox txtTopIngQty = null!;

        private List<CategoryDto> _categories = new();
        private List<MenuItemDto> _items = new();
        private List<ToppingDto> _toppings = new();
        private List<IngredientDto> _ingredients = new();
        private List<RecipeItemDto> _currentDishRecipe = new();
        private List<RecipeItemDto> _currentTopRecipe = new();

        private int? _editingItemId;
        private int? _editingToppingId;
        private bool _toppingFormCleared;
        private bool _suppressSelectionEvents;
        private DateTime _suppressRefreshUntilUtc = DateTime.MinValue;

        public UcAdminMenu()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadAllDataAsync();
            SignalRService.OnMenuRefreshed += HandleMenuRefreshed;
            Disposed += (s, e) =>
            {
                SignalRService.OnMenuRefreshed -= HandleMenuRefreshed;
                _itemImagePreviewLoadCts?.Cancel();
                picItemImagePreview.Image?.Dispose();
            };
        }

        private void MarkSelfMenuMutation()
        {
            if (SignalRService.IsConnected)
                _suppressRefreshUntilUtc = DateTime.UtcNow.AddSeconds(2.5);
        }

        private void HandleMenuRefreshed()
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (DateTime.UtcNow < _suppressRefreshUntilUtc) return;
            BeginInvoke(async () => await LoadAllDataAsync(fromSignalR: true));
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ THỰC ĐƠN & CÔNG THỨC",
                "Quản lý danh mục, đồ uống, topping và công thức định lượng pha chế");

            var hdrTabs = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 460,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 16, 18, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            btnTabRecipes = AdminUiHelper.CreateTabButton("2. Công thức & Topping", false);
            btnTabRecipes.Margin = new Padding(10, 0, 0, 0);
            btnTabRecipes.Click += (s, e) => SwitchTab(false);

            btnTabItems = AdminUiHelper.CreateTabButton("1. Món ăn & Danh mục", true);
            btnTabItems.Margin = new Padding(0);
            btnTabItems.Click += (s, e) => SwitchTab(true);

            hdrTabs.Controls.Add(btnTabRecipes);
            hdrTabs.Controls.Add(btnTabItems);
            header.Controls.Add(hdrTabs);

            var contentHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            pnlTabItems = BuildItemsTab();
            pnlTabRecipes = BuildRecipesTab();
            pnlTabRecipes.Visible = false;

            contentHost.Controls.Add(pnlTabItems);
            contentHost.Controls.Add(pnlTabRecipes);

            Controls.Add(contentHost);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private Panel BuildItemsTab()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 63f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37f));

            // LEFT: Tìm kiếm + Lưới món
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
            txtSearchItem = new ModernTextBox
            {
                Location = new Point(0, 2),
                Size = new Size(260, 40),
                Placeholder = "Tìm tên món..."
            };
            AdminUiHelper.AttachSearchDebounce(this, txtSearchItem, LoadItemsAsync, 300);

            cboFilterCat = AdminUiHelper.CreateStyledComboBox(272, 7, 180);
            cboFilterCat.SelectedIndexChanged += async (s, e) =>
            {
                if (!_suppressSelectionEvents) await LoadItemsAsync();
            };

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Location = new Point(464, 3),
                Size = new Size(96, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await LoadAllDataAsync();

            filterBar.Controls.AddRange(new Control[] { txtSearchItem, cboFilterCat, btnRefresh });

            dgvItems = AdminUiHelper.CreateFlatGrid();
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaMon", HeaderText = "Mã", FillWeight = 10 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenMon", HeaderText = "Tên món", FillWeight = 34 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenDM", HeaderText = "Danh mục", FillWeight = 20 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonGia", HeaderText = "Đơn giá", FillWeight = 16 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "TrangThai", HeaderText = "Trạng thái", FillWeight = 20 });
            dgvItems.Columns["TenMon"]!.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            dgvItems.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
            dgvItems.SelectionChanged += DgvItems_SelectionChanged;
            dgvItems.CellFormatting += DgvItems_CellFormatting;

            var gridContainer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            gridContainer.Controls.Add(dgvItems);

            leftCard.Controls.Add(gridContainer);
            leftCard.Controls.Add(filterBar);

            // RIGHT: Form Món + Quản lý Danh mục
            var rightStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 2,
                ColumnCount = 1,
                BackColor = Color.Transparent
            };
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 70f));
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 30f));

            var pnlItemForm = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10),
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            lblItemFormTitle = new Label
            {
                Text = "THÔNG TIN MÓN ĂN / THỨC UỐNG",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(16, 14),
                AutoSize = true
            };
            pnlItemForm.Controls.Add(lblItemFormTitle);

            int fx = 16, fw = 320, fy = 46;
            pnlItemForm.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên món *", fx, fy));
            txtItemName = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 40), Placeholder = "VD: Cà phê Sữa Đá" };
            pnlItemForm.Controls.Add(txtItemName);

            fy += 70;
            pnlItemForm.Controls.Add(AdminUiHelper.CreateFieldLabel("Đơn giá (VNĐ) *", fx, fy));
            txtItemPrice = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(150, 40), Placeholder = "VD: 35000" };
            pnlItemForm.Controls.Add(txtItemPrice);

            pnlItemForm.Controls.Add(AdminUiHelper.CreateFieldLabel("Trạng thái", fx + 162, fy));
            cboItemStatus = AdminUiHelper.CreateStyledComboBox(fx + 162, fy + 26, 158);
            cboItemStatus.Items.AddRange(new object[] { "ConHang", "HetHang", "NgungKinhDoanh" });
            cboItemStatus.SelectedIndex = 0;
            pnlItemForm.Controls.Add(cboItemStatus);

            fy += 70;
            pnlItemForm.Controls.Add(AdminUiHelper.CreateFieldLabel("Danh mục *", fx, fy));
            cboItemCat = AdminUiHelper.CreateStyledComboBox(fx, fy + 24, fw);
            pnlItemForm.Controls.Add(cboItemCat);

            fy += 66;
            pnlItemForm.Controls.Add(AdminUiHelper.CreateFieldLabel("Đường dẫn / URL ảnh (tùy chọn)", fx, fy));
            txtItemImage = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 40), Placeholder = "VD: images/caphesuada.png" };
            txtItemImage.ValueChanged += async (s, e) => await RefreshItemImagePreviewAsync();
            pnlItemForm.Controls.Add(txtItemImage);

            picItemImagePreview = new PictureBox
            {
                Location = new Point(fx, fy + 70),
                Size = new Size(160, 90),
                BackColor = CafeTheme.SoftInputBg,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            lblItemImagePreviewStatus = new Label
            {
                Text = "Nhập URL hoặc đường dẫn ảnh để xem trước.",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(fx + 170, fy + 70),
                Size = new Size(fw - 170, 90),
                UseMnemonic = false
            };
            pnlItemForm.Controls.AddRange(new Control[] { picItemImagePreview, lblItemImagePreviewStatus });

            fy += 170;
            var btnAddItem = new RoundedButton
            {
                Text = "Thêm món",
                Location = new Point(fx, fy),
                Size = new Size(102, 38),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnAddItem.Click += async (s, e) => await SaveItemAsync(isNew: true);

            var btnUpdateItem = new RoundedButton
            {
                Text = "Lưu sửa",
                Location = new Point(fx + 109, fy),
                Size = new Size(102, 38),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover
            };
            btnUpdateItem.Click += async (s, e) => await SaveItemAsync(isNew: false);

            var btnDeleteItem = new RoundedButton
            {
                Text = "Xóa / Ngừng",
                Location = new Point(fx + 218, fy),
                Size = new Size(102, 38),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48)
            };
            btnDeleteItem.Click += async (s, e) => await DeleteItemAsync();

            var btnClearItem = new RoundedButton
            {
                Text = "Làm mới form",
                Location = new Point(fx, fy + 46),
                Size = new Size(fw, 34),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClearItem.Click += (s, e) => ClearItemForm();

            pnlItemForm.Controls.AddRange(new Control[] { btnAddItem, btnUpdateItem, btnDeleteItem, btnClearItem });

            // Card Danh mục
            var pnlCat = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };
            pnlCat.Controls.Add(new Label
            {
                Text = "QUẢN LÝ DANH MỤC",
                Font = CafeTheme.FontSubHeading(10f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(16, 12),
                AutoSize = true
            });

            cboCatManage = AdminUiHelper.CreateStyledComboBox(16, 40, 320);
            cboCatManage.SelectedIndexChanged += (s, e) =>
            {
                if (cboCatManage.SelectedItem is CategoryDto c)
                    txtCatName.Value = c.TenDM;
            };
            txtCatName = new ModernTextBox
            {
                Location = new Point(16, 78),
                Size = new Size(320, 38),
                Placeholder = "Tên danh mục mới hoặc sửa..."
            };

            var btnAddCat = new RoundedButton
            {
                Text = "Thêm DM",
                Location = new Point(16, 124),
                Size = new Size(102, 34),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnAddCat.Click += async (s, e) => await SaveCategoryAsync(isNew: true);

            var btnRenCat = new RoundedButton
            {
                Text = "Đổi tên",
                Location = new Point(125, 124),
                Size = new Size(102, 34),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145)
            };
            btnRenCat.Click += async (s, e) => await SaveCategoryAsync(isNew: false);

            var btnDelCat = new RoundedButton
            {
                Text = "Xóa DM",
                Location = new Point(234, 124),
                Size = new Size(102, 34),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48)
            };
            btnDelCat.Click += async (s, e) => await DeleteCategoryAsync();

            pnlCat.Controls.AddRange(new Control[] { cboCatManage, txtCatName, btnAddCat, btnRenCat, btnDelCat });

            rightStack.Controls.Add(pnlItemForm, 0, 0);
            rightStack.Controls.Add(pnlCat, 0, 1);

            root.Controls.Add(leftCard, 0, 0);
            root.Controls.Add(rightStack, 1, 0);
            return root;
        }

        private Panel BuildRecipesTab()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            // LEFT: Công thức định lượng Món (CONGTHUCDINHLUONG)
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var topDish = new Panel { Dock = DockStyle.Top, Height = 136, BackColor = Color.Transparent };
            topDish.Controls.Add(new Label
            {
                Text = "CÔNG THỨC ĐỊNH LƯỢNG MÓN (1 LY / PHẦN)",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(0, 0),
                AutoSize = true
            });
            topDish.Controls.Add(AdminUiHelper.CreateFieldLabel("Chọn món cần cấu hình công thức:", 0, 28));
            cboRecipeDish = AdminUiHelper.CreateStyledComboBox(0, 50, 440);
            cboRecipeDish.SelectedIndexChanged += async (s, e) =>
            {
                if (!_suppressSelectionEvents) await LoadDishRecipeAsync();
            };

            topDish.Controls.Add(AdminUiHelper.CreateFieldLabel("Nguyên liệu", 0, 84));
            cboDishIng = AdminUiHelper.CreateStyledComboBox(0, 104, 190);

            topDish.Controls.Add(AdminUiHelper.CreateFieldLabel("Định mức", 198, 84));
            txtDishIngQty = new ModernTextBox { Location = new Point(198, 100), Size = new Size(105, 34), Placeholder = "VD: 25" };

            var btnAddIng = new RoundedButton
            {
                Text = "+ Thêm",
                Location = new Point(310, 100),
                Size = new Size(80, 34),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145)
            };
            btnAddIng.Click += (s, e) => AddIngredientToRecipe(isTopping: false);

            var btnRemoveIng = new RoundedButton
            {
                Text = "Gỡ",
                Location = new Point(396, 100),
                Size = new Size(54, 34),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48)
            };
            btnRemoveIng.Click += (s, e) => RemoveIngredientFromRecipe(isTopping: false);

            topDish.Controls.AddRange(new Control[] { cboRecipeDish, cboDishIng, txtDishIngQty, btnAddIng, btnRemoveIng });

            dgvDishRecipe = AdminUiHelper.CreateFlatGrid();
            dgvDishRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNL", HeaderText = "Mã NL", FillWeight = 15 });
            dgvDishRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNL", HeaderText = "Nguyên liệu", FillWeight = 45 });
            dgvDishRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuongCan", HeaderText = "Số lượng cần", FillWeight = 22 });
            dgvDishRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonViTinh", HeaderText = "ĐVT", FillWeight = 18 });

            var bottomDish = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(0, 10, 0, 0), BackColor = Color.Transparent };
            var btnSaveDishRecipe = new RoundedButton
            {
                Text = "LƯU CÔNG THỨC MÓN",
                Dock = DockStyle.Fill,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnSaveDishRecipe.Click += async (s, e) => await SaveDishRecipeAsync();
            bottomDish.Controls.Add(btnSaveDishRecipe);

            var dishGridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 4), BackColor = Color.Transparent };
            dishGridWrap.Controls.Add(dgvDishRecipe);

            leftCard.Controls.Add(dishGridWrap);
            leftCard.Controls.Add(bottomDish);
            leftCard.Controls.Add(topDish);

            // RIGHT: Topping & Công thức Topping (TOPPING + NGUYENLIEU_TOPPING)
            var rightCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(10, 0, 0, 0),
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var rightLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                RowCount = 2,
                ColumnCount = 1,
                BackColor = Color.Transparent
            };
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));

            // Top Half: Danh sách & CRUD Topping
            var pnlTopCrud = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            var topHeader = new Panel { Dock = DockStyle.Top, Height = 128, BackColor = Color.Transparent };
            topHeader.Controls.Add(new Label
            {
                Text = "QUẢN LÝ TOPPING & DANH MỤC ÁP DỤNG",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(0, 0),
                AutoSize = true,
                UseMnemonic = false
            });
            topHeader.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên topping", 0, 24));
            txtToppingName = new ModernTextBox { Location = new Point(0, 44), Size = new Size(162, 34), Placeholder = "VD: Kem Cheese" };

            topHeader.Controls.Add(AdminUiHelper.CreateFieldLabel("Giá (đ)", 168, 24));
            txtToppingPrice = new ModernTextBox { Location = new Point(168, 44), Size = new Size(82, 34), Placeholder = "8000" };

            var btnNewTop = new RoundedButton { Text = "Mới", Location = new Point(256, 44), Size = new Size(54, 34), NormalColor = CafeTheme.CreamBg, HoverColor = CafeTheme.BorderNormal, ForeColor = CafeTheme.EspressoDark, BorderColor = CafeTheme.BorderNormal, BorderThickness = 1f };
            btnNewTop.Click += (s, e) => ClearToppingForm();
            var btnAddTop = new RoundedButton { Text = "Thêm", Location = new Point(314, 44), Size = new Size(60, 34), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAddTop.Click += async (s, e) => await SaveToppingAsync(isNew: true);
            var btnEditTop = new RoundedButton { Text = "Sửa", Location = new Point(378, 44), Size = new Size(56, 34), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnEditTop.Click += async (s, e) => await SaveToppingAsync(isNew: false);
            var btnDelTop = new RoundedButton { Text = "Xóa", Location = new Point(438, 44), Size = new Size(56, 34), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
            btnDelTop.Click += async (s, e) => await DeleteToppingAsync();

            flpToppingCats = new FlowLayoutPanel
            {
                Location = new Point(0, 84),
                Size = new Size(520, 38),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent,
                AutoScroll = true,
                WrapContents = false
            };

            topHeader.Controls.AddRange(new Control[] { txtToppingName, txtToppingPrice, btnNewTop, btnAddTop, btnEditTop, btnDelTop, flpToppingCats });

            dgvToppings = AdminUiHelper.CreateFlatGrid();
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaTopping", HeaderText = "Mã", FillWeight = 11 });
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenTopping", HeaderText = "Tên Topping", FillWeight = 36 });
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonGia", HeaderText = "Đơn giá", FillWeight = 18 });
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "DanhMucApDung", HeaderText = "Áp dụng cho danh mục", FillWeight = 35 });
            dgvToppings.SelectionChanged += DgvToppings_SelectionChanged;

            pnlTopCrud.Controls.Add(dgvToppings);
            pnlTopCrud.Controls.Add(topHeader);

            // Bottom Half: Định lượng Topping
            var pnlTopRecipe = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 0), BackColor = Color.Transparent };
            var trTop = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = Color.Transparent };
            trTop.Controls.Add(new Label
            {
                Text = "ĐỊNH LƯỢNG NGUYÊN LIỆU CHO TOPPING ĐANG CHỌN",
                Font = CafeTheme.FontSubHeading(9.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(0, 0),
                AutoSize = true
            });
            cboTopIng = AdminUiHelper.CreateStyledComboBox(0, 30, 190);
            txtTopIngQty = new ModernTextBox { Location = new Point(198, 26), Size = new Size(105, 34), Placeholder = "VD: 30" };
            var btnAddTopIng = new RoundedButton { Text = "+ Thêm", Location = new Point(310, 26), Size = new Size(80, 34), NormalColor = CafeTheme.InfoBlue, HoverColor = Color.FromArgb(32, 86, 145) };
            btnAddTopIng.Click += (s, e) => AddIngredientToRecipe(isTopping: true);
            var btnRemTopIng = new RoundedButton { Text = "Gỡ", Location = new Point(396, 26), Size = new Size(54, 34), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
            btnRemTopIng.Click += (s, e) => RemoveIngredientFromRecipe(isTopping: true);
            trTop.Controls.AddRange(new Control[] { cboTopIng, txtTopIngQty, btnAddTopIng, btnRemTopIng });

            dgvToppingRecipe = AdminUiHelper.CreateFlatGrid();
            dgvToppingRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNL", HeaderText = "Mã NL", FillWeight = 15 });
            dgvToppingRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenNL", HeaderText = "Nguyên liệu", FillWeight = 45 });
            dgvToppingRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuongCan", HeaderText = "Số lượng cần", FillWeight = 22 });
            dgvToppingRecipe.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonViTinh", HeaderText = "ĐVT", FillWeight = 18 });

            var trBottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            var btnSaveTopRecipe = new RoundedButton
            {
                Text = "LƯU ĐỊNH LƯỢNG TOPPING",
                Dock = DockStyle.Fill,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnSaveTopRecipe.Click += async (s, e) => await SaveToppingRecipeAsync();
            trBottom.Controls.Add(btnSaveTopRecipe);

            pnlTopRecipe.Controls.Add(dgvToppingRecipe);
            pnlTopRecipe.Controls.Add(trBottom);
            pnlTopRecipe.Controls.Add(trTop);

            rightLayout.Controls.Add(pnlTopCrud, 0, 0);
            rightLayout.Controls.Add(pnlTopRecipe, 0, 1);
            rightCard.Controls.Add(rightLayout);

            root.Controls.Add(leftCard, 0, 0);
            root.Controls.Add(rightCard, 1, 0);
            return root;
        }

        private void SwitchTab(bool showItems)
        {
            pnlTabItems.Visible = showItems;
            pnlTabRecipes.Visible = !showItems;
            AdminUiHelper.SetTabButtonState(btnTabItems, showItems);
            AdminUiHelper.SetTabButtonState(btnTabRecipes, !showItems);
        }

        private async Task LoadAllDataAsync(bool fromSignalR = false)
        {
            int prevDishId = cboRecipeDish.SelectedItem is MenuItemDto d ? d.MaMon : 0;
            await Task.WhenAll(LoadCategoriesAsync(), LoadIngredientsAsync());
            await Task.WhenAll(LoadToppingsAsync(fromSignalR), LoadItemsAsync());

            int currentDishId = cboRecipeDish.SelectedItem is MenuItemDto cur ? cur.MaMon : 0;
            if (!fromSignalR || currentDishId != prevDishId)
                await LoadDishRecipeAsync();
        }

        private async Task LoadCategoriesAsync()
        {
            var res = await ApiService.GetAsync<List<CategoryDto>>("api/admin/menu/categories");
            if (!res.Success || res.Data == null) return;

            int prevFilterCatId = cboFilterCat.SelectedItem is CategoryDto fc ? fc.MaDM : 0;
            int prevItemCatId = cboItemCat.SelectedItem is CategoryDto ic ? ic.MaDM : 0;
            int prevManageCatId = cboCatManage.SelectedItem is CategoryDto mc ? mc.MaDM : 0;
            var prevCheckedCats = _toppingCatChecks.Where(x => x.Check.Checked).Select(x => x.MaDM).ToHashSet();

            _categories = res.Data;
            _suppressSelectionEvents = true;
            try
            {
                var filterList = new List<CategoryDto> { new() { MaDM = 0, TenDM = "Tất cả danh mục" } };
                filterList.AddRange(_categories);
                cboFilterCat.DataSource = filterList;
                cboFilterCat.DisplayMember = "TenDM";
                cboFilterCat.ValueMember = "MaDM";
                cboFilterCat.SelectedItem = filterList.FirstOrDefault(x => x.MaDM == prevFilterCatId) ?? filterList[0];

                var itemCats = _categories.ToList();
                cboItemCat.DataSource = itemCats;
                cboItemCat.DisplayMember = "TenDM";
                cboItemCat.ValueMember = "MaDM";
                if (prevItemCatId > 0)
                {
                    var matchItemCat = itemCats.FirstOrDefault(x => x.MaDM == prevItemCatId);
                    if (matchItemCat != null) cboItemCat.SelectedItem = matchItemCat;
                }

                var manageCats = _categories.ToList();
                cboCatManage.DataSource = manageCats;
                cboCatManage.DisplayMember = "TenDM";
                cboCatManage.ValueMember = "MaDM";
                var matchManageCat = prevManageCatId > 0
                    ? manageCats.FirstOrDefault(x => x.MaDM == prevManageCatId)
                    : null;
                if (matchManageCat != null)
                {
                    cboCatManage.SelectedItem = matchManageCat;
                }
                else if (manageCats.Count > 0)
                {
                    txtCatName.Value = manageCats[0].TenDM;
                }

                CafeTheme.DisposeChildren(flpToppingCats);
                _toppingCatChecks.Clear();
                foreach (var cat in _categories)
                {
                    var chk = new CheckBox
                    {
                        Text = cat.TenDM,
                        AutoSize = true,
                        Checked = prevCheckedCats.Contains(cat.MaDM),
                        Font = CafeTheme.FontSmall(8.5f),
                        Margin = new Padding(0, 4, 10, 0)
                    };
                    _toppingCatChecks.Add((chk, cat.MaDM));
                    flpToppingCats.Controls.Add(chk);
                }
            }
            finally { _suppressSelectionEvents = false; }
        }

        private async Task LoadItemsAsync()
        {
            int catId = cboFilterCat.SelectedItem is CategoryDto c ? c.MaDM : 0;
            string kw = Uri.EscapeDataString(txtSearchItem.Value.Trim());
            var res = await ApiService.GetAsync<List<MenuItemDto>>($"api/admin/menu/items?categoryId={catId}&keyword={kw}");
            if (!res.Success || res.Data == null) return;

            _items = res.Data;
            _suppressSelectionEvents = true;
            try
            {
                dgvItems.Rows.Clear();
                foreach (var item in _items)
                {
                    dgvItems.Rows.Add(item.MaMon, item.TenMon, item.TenDM, $"{item.DonGia:N0} đ", FormatStatusText(item.TrangThai));
                }

                SelectGridRowById(dgvItems, "MaMon", _editingItemId);

                int prevDishId = cboRecipeDish.SelectedItem is MenuItemDto d ? d.MaMon : 0;
                cboRecipeDish.DataSource = _items.ToList();
                cboRecipeDish.DisplayMember = "TenMon";
                cboRecipeDish.ValueMember = "MaMon";
                if (prevDishId > 0)
                {
                    var match = _items.FirstOrDefault(x => x.MaMon == prevDishId);
                    if (match != null) cboRecipeDish.SelectedItem = match;
                }
            }
            finally { _suppressSelectionEvents = false; }
        }

        private static bool SelectGridRowById(DataGridView grid, string columnName, int? id)
        {
            grid.ClearSelection();
            if (!id.HasValue) return false;

            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Cells[columnName].Value != null && Convert.ToInt32(row.Cells[columnName].Value) == id.Value)
                {
                    row.Selected = true;
                    return true;
                }
            }
            return false;
        }

        private async Task LoadIngredientsAsync()
        {
            var res = await ApiService.GetAsync<List<IngredientDto>>("api/admin/inventory/ingredients");
            if (!res.Success || res.Data == null) return;
            _ingredients = res.Data;

            cboDishIng.DataSource = _ingredients.ToList();
            cboDishIng.DisplayMember = "TenNL";
            cboDishIng.ValueMember = "MaNL";

            cboTopIng.DataSource = _ingredients.ToList();
            cboTopIng.DisplayMember = "TenNL";
            cboTopIng.ValueMember = "MaNL";
        }

        private async Task LoadToppingsAsync(bool fromSignalR = false)
        {
            var res = await ApiService.GetAsync<List<ToppingDto>>("api/admin/menu/toppings");
            if (!res.Success || res.Data == null) return;
            _toppings = res.Data;

            bool selectedExisting;
            _suppressSelectionEvents = true;
            try
            {
                dgvToppings.Rows.Clear();
                var catNameMap = _categories.ToDictionary(c => c.MaDM, c => c.TenDM);
                foreach (var tp in _toppings)
                {
                    string catNames = tp.CategoryIds != null && tp.CategoryIds.Count > 0
                        ? string.Join(", ", tp.CategoryIds.Where(catNameMap.ContainsKey).Select(id => catNameMap[id]))
                        : "(Chưa gán)";
                    dgvToppings.Rows.Add(tp.MaTopping, tp.TenTopping, $"{tp.DonGia:N0} đ", catNames);
                }

                selectedExisting = SelectGridRowById(dgvToppings, "MaTopping", _editingToppingId);
            }
            finally { _suppressSelectionEvents = false; }

            if (fromSignalR) return;

            if (selectedExisting)
            {
                DgvToppings_SelectionChanged(null, EventArgs.Empty);
            }
            else if (!_toppingFormCleared && _toppings.Count > 0 && dgvToppings.Rows.Count > 0)
            {
                dgvToppings.Rows[0].Selected = true;
                DgvToppings_SelectionChanged(null, EventArgs.Empty);
            }
        }

        private async Task RefreshItemImagePreviewAsync()
        {
            _itemImagePreviewLoadCts?.Cancel();
            var oldImage = picItemImagePreview.Image;
            picItemImagePreview.Image = null;
            oldImage?.Dispose();

            string imagePath = txtItemImage.Value.Trim();
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                _itemImagePreviewLoadCts = null;
                lblItemImagePreviewStatus.Text = "Chưa có ảnh xem trước.";
                return;
            }

            var request = new CancellationTokenSource();
            _itemImagePreviewLoadCts = request;
            lblItemImagePreviewStatus.Text = "Đang tải ảnh xem trước...";

            try
            {
                await Task.Delay(250, request.Token);
                byte[]? bytes = await MenuImageResolver.ResolveAsync(imagePath, request.Token);
                if (!ReferenceEquals(_itemImagePreviewLoadCts, request) || IsDisposed) return;
                if (bytes == null || bytes.Length == 0)
                {
                    lblItemImagePreviewStatus.Text = "Không thể tải ảnh xem trước.";
                    return;
                }

                if (request.IsCancellationRequested || IsDisposed) return;
                ShowItemImagePreview(bytes);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
            }
            catch (ArgumentException)
            {
                if (ReferenceEquals(_itemImagePreviewLoadCts, request))
                    lblItemImagePreviewStatus.Text = "Tệp ảnh không hợp lệ.";
            }
            finally
            {
                if (ReferenceEquals(_itemImagePreviewLoadCts, request))
                    _itemImagePreviewLoadCts = null;
                request.Dispose();
            }
        }

        private void ShowItemImagePreview(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            using var source = Image.FromStream(stream);
            var preview = new Bitmap(source);
            var oldImage = picItemImagePreview.Image;
            picItemImagePreview.Image = preview;
            oldImage?.Dispose();
            lblItemImagePreviewStatus.Text = "Ảnh xem trước đã tải.";
        }

        private void DgvItems_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents || dgvItems.SelectedRows.Count == 0) return;
            int maMon = Convert.ToInt32(dgvItems.SelectedRows[0].Cells["MaMon"].Value);
            var item = _items.FirstOrDefault(x => x.MaMon == maMon);
            if (item == null) return;

            _editingItemId = item.MaMon;
            lblItemFormTitle.Text = $"CHỈNH SỬA MÓN #{item.MaMon}";
            txtItemName.Value = item.TenMon;
            txtItemPrice.Value = item.DonGia.ToString("0.##", CultureInfo.InvariantCulture);
            txtItemImage.Value = item.HinhAnh ?? string.Empty;
            cboItemStatus.SelectedItem = item.TrangThai;

            var catMatch = _categories.FirstOrDefault(c => c.MaDM == item.MaDM);
            if (catMatch != null) cboItemCat.SelectedItem = catMatch;
        }

        private void DgvItems_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvItems.Columns[e.ColumnIndex].Name != "TrangThai" || e.Value == null) return;
            string text = e.Value.ToString() ?? string.Empty;
            if (text.Contains("Còn hàng"))
                e.CellStyle!.ForeColor = CafeTheme.SuccessGreen;
            else if (text.Contains("Hết hàng"))
                e.CellStyle!.ForeColor = CafeTheme.WarningAmber;
            else
                e.CellStyle!.ForeColor = CafeTheme.DangerRed;
        }

        private static string FormatStatusText(string status) => status switch
        {
            "ConHang" => "Còn hàng",
            "HetHang" => "Hết hàng",
            "NgungKinhDoanh" => "Ngừng kinh doanh",
            _ => status
        };

        private void ClearItemForm()
        {
            _editingItemId = null;
            lblItemFormTitle.Text = "THÊM MÓN ĂN / THỨC UỐNG MỚI";
            txtItemName.ClearValue();
            txtItemPrice.ClearValue();
            txtItemImage.ClearValue();
            if (cboItemStatus.Items.Count > 0) cboItemStatus.SelectedIndex = 0;
            dgvItems.ClearSelection();
        }

        private async Task SaveItemAsync(bool isNew)
        {
            if (!isNew && !_editingItemId.HasValue)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn một món trong bảng để cập nhật.", "Chưa chọn món", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtItemPrice.Value.Trim().Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal price) || price <= 0)
            {
                MessageBox.Show(FindForm(), "Đơn giá phải là số hợp lệ lớn hơn 0.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (cboItemCat.SelectedItem is not CategoryDto cat)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn danh mục cho món.", "Thiếu danh mục", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertMenuItemRequest
            {
                TenMon = txtItemName.Value.Trim(),
                DonGia = price,
                MaDM = cat.MaDM,
                HinhAnh = string.IsNullOrWhiteSpace(txtItemImage.Value) ? null : txtItemImage.Value.Trim(),
                TrangThai = cboItemStatus.SelectedItem?.ToString() ?? "ConHang"
            };

            MarkSelfMenuMutation();
            var res = isNew
                ? await ApiService.PostAsync<UpsertMenuItemRequest, MenuItemDto>("api/admin/menu/items", req)
                : await ApiService.PutAsync<UpsertMenuItemRequest, MenuItemDto>($"api/admin/menu/items/{_editingItemId!.Value}", req);

            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lưu món thất bại", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            NotificationService.Push("Cập nhật thực đơn", res.Message, NotificationKind.Success, "menu");
            ClearItemForm();
            await LoadItemsAsync();
        }

        private async Task DeleteItemAsync()
        {
            if (!_editingItemId.HasValue)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn món cần xóa.", "Chưa chọn món", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(FindForm(), "Xóa món này? (Nếu món đã có trong hóa đơn, hệ thống sẽ tự động chuyển sang Ngừng kinh doanh)",
                "Xác nhận xóa món", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            MarkSelfMenuMutation();
            var res = await ApiService.DeleteAsync<DeleteMenuItemResult>($"api/admin/menu/items/{_editingItemId.Value}");
            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lỗi xóa món", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            NotificationService.Push("Đã cập nhật món", res.Message, NotificationKind.Success, "menu");
            ClearItemForm();
            await LoadItemsAsync();
        }

        private async Task SaveCategoryAsync(bool isNew)
        {
            string name = txtCatName.Value.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(FindForm(), "Vui lòng nhập tên danh mục.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertCategoryRequest { TenDM = name };
            ApiResponse<CategoryDto> res;
            MarkSelfMenuMutation();
            if (isNew)
            {
                res = await ApiService.PostAsync<UpsertCategoryRequest, CategoryDto>("api/admin/menu/categories", req);
            }
            else
            {
                if (cboCatManage.SelectedItem is not CategoryDto cat)
                {
                    _suppressRefreshUntilUtc = DateTime.MinValue;
                    MessageBox.Show(FindForm(), "Chưa chọn danh mục để đổi tên.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                res = await ApiService.PutAsync<UpsertCategoryRequest, CategoryDto>($"api/admin/menu/categories/{cat.MaDM}", req);
            }

            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lỗi danh mục", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            NotificationService.Push("Cập nhật danh mục", res.Message, NotificationKind.Success, "menu");
            await LoadCategoriesAsync();
            await LoadItemsAsync();
        }

        private async Task DeleteCategoryAsync()
        {
            if (cboCatManage.SelectedItem is not CategoryDto cat) return;
            if (MessageBox.Show(FindForm(), $"Xóa danh mục '{cat.TenDM}'?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            MarkSelfMenuMutation();
            var res = await ApiService.DeleteAsync<bool>($"api/admin/menu/categories/{cat.MaDM}");
            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Không thể xóa danh mục", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            NotificationService.Push("Đã xóa danh mục", res.Message, NotificationKind.Success, "menu");
            await LoadCategoriesAsync();
        }

        // ==================== TAB 2: CÔNG THỨC & TOPPING ====================

        private async Task LoadDishRecipeAsync()
        {
            if (cboRecipeDish.SelectedItem is not MenuItemDto dish) return;
            var res = await ApiService.GetAsync<List<RecipeItemDto>>($"api/admin/menu/recipe/{dish.MaMon}");
            if (!res.Success || res.Data == null) return;

            _currentDishRecipe = res.Data;
            RenderRecipeGrid(dgvDishRecipe, _currentDishRecipe);
        }

        private void ClearToppingForm()
        {
            _toppingFormCleared = true;
            _editingToppingId = null;
            txtToppingName.ClearValue();
            txtToppingPrice.ClearValue();
            foreach (var (chk, _) in _toppingCatChecks)
                chk.Checked = false;
            _currentTopRecipe.Clear();
            RenderRecipeGrid(dgvToppingRecipe, _currentTopRecipe);
            _suppressSelectionEvents = true;
            try { dgvToppings.ClearSelection(); }
            finally { _suppressSelectionEvents = false; }
        }

        private async void DgvToppings_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents || dgvToppings.SelectedRows.Count == 0) return;
            int id = Convert.ToInt32(dgvToppings.SelectedRows[0].Cells["MaTopping"].Value);
            var tp = _toppings.FirstOrDefault(x => x.MaTopping == id);
            if (tp == null) return;

            _toppingFormCleared = false;
            _editingToppingId = tp.MaTopping;
            txtToppingName.Value = tp.TenTopping;
            txtToppingPrice.Value = tp.DonGia.ToString("0.##", CultureInfo.InvariantCulture);

            foreach (var (chk, maDM) in _toppingCatChecks)
                chk.Checked = tp.CategoryIds != null && tp.CategoryIds.Contains(maDM);

            var res = await ApiService.GetAsync<List<RecipeItemDto>>($"api/admin/menu/topping-recipe/{tp.MaTopping}");
            if (res.Success && res.Data != null)
            {
                _currentTopRecipe = res.Data;
                RenderRecipeGrid(dgvToppingRecipe, _currentTopRecipe);
            }
        }

        private static void RenderRecipeGrid(DataGridView grid, List<RecipeItemDto> items)
        {
            grid.Rows.Clear();
            foreach (var r in items)
                grid.Rows.Add(r.MaNL, r.TenNL, r.SoLuongCan.ToString("0.##"), r.DonViTinh);
        }

        private void AddIngredientToRecipe(bool isTopping)
        {
            var cbo = isTopping ? cboTopIng : cboDishIng;
            var txtQty = isTopping ? txtTopIngQty : txtDishIngQty;
            var list = isTopping ? _currentTopRecipe : _currentDishRecipe;
            var grid = isTopping ? dgvToppingRecipe : dgvDishRecipe;

            if (cbo.SelectedItem is not IngredientDto ing)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn nguyên liệu.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!AdminUiHelper.ParseQuantity(txtQty.Value, out decimal qty) || qty <= 0)
            {
                MessageBox.Show(FindForm(), "Định mức nguyên liệu phải là số dương (> 0).", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var existing = list.FirstOrDefault(x => x.MaNL == ing.MaNL);
            if (existing != null)
                existing.SoLuongCan = qty;
            else
                list.Add(new RecipeItemDto { MaNL = ing.MaNL, TenNL = ing.TenNL, DonViTinh = ing.DonViTinh, SoLuongCan = qty });

            txtQty.ClearValue();
            RenderRecipeGrid(grid, list);
        }

        private void RemoveIngredientFromRecipe(bool isTopping)
        {
            var list = isTopping ? _currentTopRecipe : _currentDishRecipe;
            var grid = isTopping ? dgvToppingRecipe : dgvDishRecipe;
            if (grid.SelectedRows.Count == 0) return;

            int maNL = Convert.ToInt32(grid.SelectedRows[0].Cells["MaNL"].Value);
            list.RemoveAll(x => x.MaNL == maNL);
            RenderRecipeGrid(grid, list);
        }

        private async Task SaveDishRecipeAsync()
        {
            if (cboRecipeDish.SelectedItem is not MenuItemDto dish) return;
            var req = new SaveRecipeRequest
            {
                Items = _currentDishRecipe.Select(x => new RecipeItemInput { MaNL = x.MaNL, SoLuongCan = x.SoLuongCan }).ToList()
            };

            MarkSelfMenuMutation();
            var res = await ApiService.PostAsync<SaveRecipeRequest, List<RecipeItemDto>>($"api/admin/menu/recipe/{dish.MaMon}", req);
            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lỗi lưu công thức", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            NotificationService.Push("Đã lưu công thức", $"Đã lưu công thức định lượng cho món '{dish.TenMon}'.", NotificationKind.Success, "menu");
        }

        private async Task SaveToppingAsync(bool isNew)
        {
            if (!isNew && !_editingToppingId.HasValue)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn topping cần sửa.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtToppingPrice.Value.Trim().Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal price) || price < 0)
            {
                MessageBox.Show(FindForm(), "Đơn giá topping không hợp lệ.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var selectedCats = _toppingCatChecks.Where(x => x.Check.Checked).Select(x => x.MaDM).ToList();
            var req = new UpsertToppingRequest { TenTopping = txtToppingName.Value.Trim(), DonGia = price, CategoryIds = selectedCats };
            MarkSelfMenuMutation();
            var res = isNew
                ? await ApiService.PostAsync<UpsertToppingRequest, ToppingDto>("api/admin/menu/toppings", req)
                : await ApiService.PutAsync<UpsertToppingRequest, ToppingDto>($"api/admin/menu/toppings/{_editingToppingId!.Value}", req);

            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lỗi topping", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            if (res.Data != null)
            {
                _toppingFormCleared = false;
                _editingToppingId = res.Data.MaTopping;
            }
            NotificationService.Push("Cập nhật topping", res.Message, NotificationKind.Success, "menu");
            await LoadToppingsAsync();
        }

        private async Task DeleteToppingAsync()
        {
            if (!_editingToppingId.HasValue) return;
            if (MessageBox.Show(FindForm(), "Xóa topping này và định lượng nguyên liệu liên quan?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            MarkSelfMenuMutation();
            var res = await ApiService.DeleteAsync<bool>($"api/admin/menu/toppings/{_editingToppingId.Value}");
            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lỗi xóa topping", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            ClearToppingForm();
            await LoadToppingsAsync();
            NotificationService.Push("Đã xóa topping", string.IsNullOrWhiteSpace(res.Message) ? "Đã xóa topping." : res.Message, NotificationKind.Success, "menu");
        }

        private async Task SaveToppingRecipeAsync()
        {
            if (!_editingToppingId.HasValue)
            {
                MessageBox.Show(FindForm(), "Vui lòng chọn một topping ở bảng trên trước.", "Chưa chọn topping", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new SaveRecipeRequest
            {
                Items = _currentTopRecipe.Select(x => new RecipeItemInput { MaNL = x.MaNL, SoLuongCan = x.SoLuongCan }).ToList()
            };

            MarkSelfMenuMutation();
            var res = await ApiService.PostAsync<SaveRecipeRequest, List<RecipeItemDto>>($"api/admin/menu/topping-recipe/{_editingToppingId.Value}", req);
            if (!res.Success)
            {
                _suppressRefreshUntilUtc = DateTime.MinValue;
                NotificationService.Push("Lỗi lưu định lượng", res.Message, NotificationKind.Warning, "menu");
                return;
            }

            NotificationService.Push("Đã lưu định lượng topping", "Đã lưu định lượng nguyên liệu cho topping.", NotificationKind.Success, "menu");
        }
    }
}

