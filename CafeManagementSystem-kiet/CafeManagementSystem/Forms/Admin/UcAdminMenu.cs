using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Globalization;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminMenu : UserControl, IAdminRefreshable
    {
        private RoundedButton btnTabItems = null!, btnTabRecipes = null!;
        private Panel pnlTabItems = null!, pnlTabRecipes = null!;

        // Tab 1: Món ăn & Danh mục
        private ModernTextBox txtSearchItem = null!;
        private ComboBox cboFilterCat = null!;
        private DataGridView dgvItems = null!;
        private Label lblItemFormTitle = null!;
        private ModernTextBox txtItemName = null!, txtItemPrice = null!, txtItemImage = null!;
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
        private DataGridView dgvToppingRecipe = null!;
        private ComboBox cboTopIng = null!;
        private ModernTextBox txtTopIngQty = null!;

        private List<CategoryDto> _categories = new();
        private List<MenuItemDto> _items = new();
        private List<MenuItemDto> _allItems = new();
        private List<ToppingDto> _toppings = new();
        private List<IngredientDto> _ingredients = new();
        private List<RecipeItemDto> _currentDishRecipe = new();
        private List<RecipeItemDto> _currentTopRecipe = new();

        private int? _editingItemId;
        private int? _editingToppingId;
        private bool _suppressSelectionEvents;
        private bool _isLoading;
        private bool _suppressNextSignalRRefresh;

        public UcAdminMenu()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadAllDataAsync();
            SignalRService.OnMenuRefreshed += HandleMenuRefreshed;
            Disposed += (s, e) => SignalRService.OnMenuRefreshed -= HandleMenuRefreshed;
        }

        public Task RefreshDataAsync() => LoadAllDataAsync();

        private void HandleMenuRefreshed()
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                // Bỏ qua 1 nhịp nếu chính màn hình này vừa gọi API làm thay đổi thực đơn
                if (_suppressNextSignalRRefresh)
                {
                    _suppressNextSignalRRefresh = false;
                    return;
                }
                await LoadAllDataAsync();
            });
        }

        private void BuildUI()
        {
            SuspendLayout();
            Size = new Size(1060, 680);
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ THỰC ĐƠN & CÔNG THỨC",
                "UC16 • Danh mục, Món ăn (Soft Delete), Topping & Định lượng",
                maxSubtitleWidth: 560);

            btnTabItems = AdminUiHelper.CreateTabButton("1. Món ăn & Danh mục", true);
            btnTabItems.Location = new Point(606, 16);
            btnTabItems.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnTabItems.Click += (s, e) => SwitchTab(true);

            btnTabRecipes = AdminUiHelper.CreateTabButton("2. Công thức & Topping", false);
            btnTabRecipes.Location = new Point(828, 16);
            btnTabRecipes.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnTabRecipes.Click += (s, e) => SwitchTab(false);

            header.Controls.Add(btnTabItems);
            header.Controls.Add(btnTabRecipes);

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
            txtSearchItem.ValueChanged += async (s, e) => await LoadItemsAsync();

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
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 65f));
            rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 35f));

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
            pnlItemForm.Controls.Add(txtItemImage);

            fy += 74;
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

            cboCatManage = AdminUiHelper.CreateStyledComboBox(16, 36, 320);
            cboCatManage.SelectedIndexChanged += (s, e) =>
            {
                if (cboCatManage.SelectedItem is CategoryDto c)
                    txtCatName.Value = c.TenDM;
            };
            txtCatName = new ModernTextBox
            {
                Location = new Point(16, 72),
                Size = new Size(320, 36),
                Placeholder = "Tên danh mục mới hoặc sửa..."
            };

            var btnAddCat = new RoundedButton
            {
                Text = "Thêm DM",
                Location = new Point(16, 116),
                Size = new Size(102, 34),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover
            };
            btnAddCat.Click += async (s, e) => await SaveCategoryAsync(isNew: true);

            var btnRenCat = new RoundedButton
            {
                Text = "Đổi tên",
                Location = new Point(125, 116),
                Size = new Size(102, 34),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145)
            };
            btnRenCat.Click += async (s, e) => await SaveCategoryAsync(isNew: false);

            var btnDelCat = new RoundedButton
            {
                Text = "Xóa DM",
                Location = new Point(234, 116),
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
            cboRecipeDish = AdminUiHelper.CreateStyledComboBox(0, 50, 420);
            cboRecipeDish.SelectedIndexChanged += async (s, e) =>
            {
                if (!_suppressSelectionEvents) await LoadDishRecipeAsync();
            };

            topDish.Controls.Add(AdminUiHelper.CreateFieldLabel("Nguyên liệu", 0, 84));
            cboDishIng = AdminUiHelper.CreateStyledComboBox(0, 104, 174);

            topDish.Controls.Add(AdminUiHelper.CreateFieldLabel("Định mức", 182, 84));
            txtDishIngQty = new ModernTextBox { Location = new Point(182, 100), Size = new Size(92, 34), Placeholder = "VD: 25" };

            var btnAddIng = new RoundedButton
            {
                Text = "+ Thêm",
                Location = new Point(280, 100),
                Size = new Size(76, 34),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145)
            };
            btnAddIng.Click += (s, e) => AddIngredientToRecipe(isTopping: false);

            var btnRemoveIng = new RoundedButton
            {
                Text = "Gỡ",
                Location = new Point(362, 100),
                Size = new Size(58, 34),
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
            var topHeader = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.Transparent };
            topHeader.Controls.Add(new Label
            {
                Text = "QUẢN LÝ TOPPING",
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(0, 0),
                AutoSize = true
            });
            var btnClearTop = new RoundedButton
            {
                Text = "Mới",
                Location = new Point(362, 0),
                Size = new Size(64, 24),
                BorderRadius = 7,
                Font = CafeTheme.FontSmall(8.5f),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClearTop.Click += (s, e) => ClearToppingForm();

            topHeader.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên topping", 0, 26));
            txtToppingName = new ModernTextBox { Location = new Point(0, 46), Size = new Size(156, 34), Placeholder = "VD: Kem Cheese" };

            topHeader.Controls.Add(AdminUiHelper.CreateFieldLabel("Giá (đ)", 162, 26));
            txtToppingPrice = new ModernTextBox { Location = new Point(162, 46), Size = new Size(86, 34), Placeholder = "8000" };

            var btnAddTop = new RoundedButton { Text = "Thêm", Location = new Point(254, 46), Size = new Size(58, 34), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAddTop.Click += async (s, e) => await SaveToppingAsync(isNew: true);
            var btnEditTop = new RoundedButton { Text = "Sửa", Location = new Point(316, 46), Size = new Size(54, 34), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnEditTop.Click += async (s, e) => await SaveToppingAsync(isNew: false);
            var btnDelTop = new RoundedButton { Text = "Xóa", Location = new Point(374, 46), Size = new Size(52, 34), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
            btnDelTop.Click += async (s, e) => await DeleteToppingAsync();

            topHeader.Controls.AddRange(new Control[] { btnClearTop, txtToppingName, txtToppingPrice, btnAddTop, btnEditTop, btnDelTop });

            dgvToppings = AdminUiHelper.CreateFlatGrid();
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaTopping", HeaderText = "Mã", FillWeight = 16 });
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenTopping", HeaderText = "Tên Topping", FillWeight = 54 });
            dgvToppings.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonGia", HeaderText = "Đơn giá", FillWeight = 30 });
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
            cboTopIng = AdminUiHelper.CreateStyledComboBox(0, 30, 174);
            txtTopIngQty = new ModernTextBox { Location = new Point(182, 26), Size = new Size(92, 34), Placeholder = "VD: 30" };
            var btnAddTopIng = new RoundedButton { Text = "+ Thêm", Location = new Point(280, 26), Size = new Size(76, 34), NormalColor = CafeTheme.InfoBlue, HoverColor = Color.FromArgb(32, 86, 145) };
            btnAddTopIng.Click += (s, e) => AddIngredientToRecipe(isTopping: true);
            var btnRemTopIng = new RoundedButton { Text = "Gỡ", Location = new Point(362, 26), Size = new Size(58, 34), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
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

        private async Task LoadAllDataAsync()
        {
            if (_isLoading) return;
            _isLoading = true;
            try
            {
                await Task.WhenAll(LoadCategoriesAsync(), LoadIngredientsAsync(), LoadToppingsAsync());
                await LoadAllDishOptionsAsync();
                await LoadItemsAsync();
                await LoadDishRecipeAsync();
            }
            finally
            {
                _isLoading = false;
            }
        }

        // Luôn nạp danh sách món đầy đủ cho dropdown Công thức (tránh bị ảnh hưởng bởi bộ lọc Tab 1)
        private async Task LoadAllDishOptionsAsync()
        {
            var res = await ApiService.GetAsync<List<MenuItemDto>>("api/admin/menu/items");
            if (!res.Success || res.Data == null) return;

            _allItems = res.Data;
            _suppressSelectionEvents = true;
            try
            {
                int prevDishId = cboRecipeDish.SelectedItem is MenuItemDto d ? d.MaMon : 0;
                cboRecipeDish.DataSource = _allItems.ToList();
                cboRecipeDish.DisplayMember = "TenMon";
                cboRecipeDish.ValueMember = "MaMon";
                if (prevDishId > 0)
                {
                    var match = _allItems.FirstOrDefault(x => x.MaMon == prevDishId);
                    if (match != null) cboRecipeDish.SelectedItem = match;
                }
            }
            finally { _suppressSelectionEvents = false; }
        }

        private async Task LoadCategoriesAsync()
        {
            var res = await ApiService.GetAsync<List<CategoryDto>>("api/admin/menu/categories");
            if (!res.Success || res.Data == null) return;

            _categories = res.Data;
            _suppressSelectionEvents = true;
            try
            {
                var filterList = new List<CategoryDto> { new() { MaDM = 0, TenDM = "Tất cả danh mục" } };
                filterList.AddRange(_categories);
                cboFilterCat.DataSource = filterList;
                cboFilterCat.DisplayMember = "TenDM";
                cboFilterCat.ValueMember = "MaDM";

                cboItemCat.DataSource = _categories.ToList();
                cboItemCat.DisplayMember = "TenDM";
                cboItemCat.ValueMember = "MaDM";

                cboCatManage.DataSource = _categories.ToList();
                cboCatManage.DisplayMember = "TenDM";
                cboCatManage.ValueMember = "MaDM";
                if (_categories.Count > 0) txtCatName.Value = _categories[0].TenDM;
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
            }
            finally { _suppressSelectionEvents = false; }

            // Nếu đang không lọc thì đồng bộ luôn danh sách món đầy đủ cho tab Công thức
            if (catId == 0 && string.IsNullOrEmpty(kw))
            {
                await LoadAllDishOptionsAsync();
            }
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

        private async Task LoadToppingsAsync()
        {
            var res = await ApiService.GetAsync<List<ToppingDto>>("api/admin/menu/toppings");
            if (!res.Success || res.Data == null) return;
            _toppings = res.Data;

            int? prevId = _editingToppingId;
            _suppressSelectionEvents = true;
            try
            {
                dgvToppings.Rows.Clear();
                foreach (var tp in _toppings)
                    dgvToppings.Rows.Add(tp.MaTopping, tp.TenTopping, $"{tp.DonGia:N0} đ");
            }
            finally { _suppressSelectionEvents = false; }

            if (_toppings.Count > 0 && dgvToppings.Rows.Count > 0)
            {
                int targetRow = 0;
                if (prevId.HasValue)
                {
                    for (int i = 0; i < dgvToppings.Rows.Count; i++)
                    {
                        if (Convert.ToInt32(dgvToppings.Rows[i].Cells["MaTopping"].Value) == prevId.Value)
                        {
                            targetRow = i;
                            break;
                        }
                    }
                }
                dgvToppings.Rows[targetRow].Selected = true;
                DgvToppings_SelectionChanged(null, EventArgs.Empty);
            }
        }

        private void ClearToppingForm()
        {
            _editingToppingId = null;
            txtToppingName.ClearValue();
            txtToppingPrice.ClearValue();
            _currentTopRecipe.Clear();
            RenderRecipeGrid(dgvToppingRecipe, _currentTopRecipe);
            dgvToppings.ClearSelection();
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
                MessageBox.Show("Vui lòng chọn một món trong bảng để cập nhật.", "Chưa chọn món", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtItemPrice.Value.Trim().Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal price) || price <= 0)
            {
                MessageBox.Show("Đơn giá phải là số hợp lệ lớn hơn 0.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (cboItemCat.SelectedItem is not CategoryDto cat)
            {
                MessageBox.Show("Vui lòng chọn danh mục cho món.", "Thiếu danh mục", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

            _suppressNextSignalRRefresh = true;
            var res = isNew
                ? await ApiService.PostAsync<UpsertMenuItemRequest, MenuItemDto>("api/admin/menu/items", req)
                : await ApiService.PutAsync<UpsertMenuItemRequest, MenuItemDto>($"api/admin/menu/items/{_editingItemId!.Value}", req);

            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Thao tác thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearItemForm();
            await LoadAllDishOptionsAsync();
            await LoadItemsAsync();
        }

        private async Task DeleteItemAsync()
        {
            if (!_editingItemId.HasValue)
            {
                MessageBox.Show("Vui lòng chọn món cần xóa.", "Chưa chọn món", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show("Xóa món này? (Nếu món đã có trong hóa đơn, hệ thống sẽ tự động chuyển sang Ngừng kinh doanh)",
                "Xác nhận xóa món", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _suppressNextSignalRRefresh = true;
            var res = await ApiService.DeleteAsync<DeleteMenuItemResult>($"api/admin/menu/items/{_editingItemId.Value}");
            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Kết quả", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearItemForm();
            await LoadAllDishOptionsAsync();
            await LoadItemsAsync();
        }

        private async Task SaveCategoryAsync(bool isNew)
        {
            string name = txtCatName.Value.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show("Vui lòng nhập tên danh mục.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertCategoryRequest { TenDM = name };
            _suppressNextSignalRRefresh = true;
            ApiResponse<CategoryDto> res;
            if (isNew)
            {
                res = await ApiService.PostAsync<UpsertCategoryRequest, CategoryDto>("api/admin/menu/categories", req);
            }
            else
            {
                if (cboCatManage.SelectedItem is not CategoryDto cat)
                {
                    _suppressNextSignalRRefresh = false;
                    MessageBox.Show("Chưa chọn danh mục để đổi tên.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                res = await ApiService.PutAsync<UpsertCategoryRequest, CategoryDto>($"api/admin/menu/categories/{cat.MaDM}", req);
            }

            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Lỗi danh mục", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await LoadCategoriesAsync();
            await LoadAllDishOptionsAsync();
            await LoadItemsAsync();
        }

        private async Task DeleteCategoryAsync()
        {
            if (cboCatManage.SelectedItem is not CategoryDto cat) return;
            if (MessageBox.Show($"Xóa danh mục '{cat.TenDM}'?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _suppressNextSignalRRefresh = true;
            var res = await ApiService.DeleteAsync<bool>($"api/admin/menu/categories/{cat.MaDM}");
            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Không thể xóa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

        private async void DgvToppings_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents || dgvToppings.SelectedRows.Count == 0) return;
            int id = Convert.ToInt32(dgvToppings.SelectedRows[0].Cells["MaTopping"].Value);
            var tp = _toppings.FirstOrDefault(x => x.MaTopping == id);
            if (tp == null) return;

            _editingToppingId = tp.MaTopping;
            txtToppingName.Value = tp.TenTopping;
            txtToppingPrice.Value = tp.DonGia.ToString("0.##", CultureInfo.InvariantCulture);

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
                MessageBox.Show("Vui lòng chọn nguyên liệu.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtQty.Value.Trim().Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal qty) || qty <= 0)
            {
                MessageBox.Show("Định mức nguyên liệu phải là số dương (> 0).", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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

            _suppressNextSignalRRefresh = true;
            var res = await ApiService.PostAsync<SaveRecipeRequest, List<RecipeItemDto>>($"api/admin/menu/recipe/{dish.MaMon}", req);
            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Lỗi lưu công thức", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show($"Đã lưu công thức định lượng cho món '{dish.TenMon}'.", "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task SaveToppingAsync(bool isNew)
        {
            if (!isNew && !_editingToppingId.HasValue)
            {
                MessageBox.Show("Vui lòng chọn topping cần sửa.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!decimal.TryParse(txtToppingPrice.Value.Trim().Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal price) || price < 0)
            {
                MessageBox.Show("Đơn giá topping không hợp lệ.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertToppingRequest { TenTopping = txtToppingName.Value.Trim(), DonGia = price };
            _suppressNextSignalRRefresh = true;
            var res = isNew
                ? await ApiService.PostAsync<UpsertToppingRequest, ToppingDto>("api/admin/menu/toppings", req)
                : await ApiService.PutAsync<UpsertToppingRequest, ToppingDto>($"api/admin/menu/toppings/{_editingToppingId!.Value}", req);

            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Lỗi topping", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (res.Data != null) _editingToppingId = res.Data.MaTopping;
            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await LoadToppingsAsync();
        }

        private async Task DeleteToppingAsync()
        {
            if (!_editingToppingId.HasValue) return;
            if (MessageBox.Show("Xóa topping này và định lượng nguyên liệu liên quan?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _suppressNextSignalRRefresh = true;
            var res = await ApiService.DeleteAsync<bool>($"api/admin/menu/toppings/{_editingToppingId.Value}");
            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ClearToppingForm();
            await LoadToppingsAsync();
        }

        private async Task SaveToppingRecipeAsync()
        {
            if (!_editingToppingId.HasValue)
            {
                MessageBox.Show("Vui lòng chọn một topping ở bảng trên trước.", "Chưa chọn topping", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new SaveRecipeRequest
            {
                Items = _currentTopRecipe.Select(x => new RecipeItemInput { MaNL = x.MaNL, SoLuongCan = x.SoLuongCan }).ToList()
            };

            _suppressNextSignalRRefresh = true;
            var res = await ApiService.PostAsync<SaveRecipeRequest, List<RecipeItemDto>>($"api/admin/menu/topping-recipe/{_editingToppingId.Value}", req);
            if (!res.Success)
            {
                _suppressNextSignalRRefresh = false;
                MessageBox.Show(res.Message, "Lỗi lưu định lượng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show("Đã lưu định lượng nguyên liệu cho topping.", "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}

