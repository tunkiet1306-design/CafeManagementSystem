using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Customer
{
    public class FrmCustomerMain : Form
    {
        private RoundedButton btnTabMenu = null!, btnTabTrack = null!;
        private Panel pnlMenuView = null!, pnlTrackView = null!;

        // Tab Thực đơn & Giỏ hàng
        private FlowLayoutPanel flpCategories = null!;
        private FlowLayoutPanel flpMenuItems = null!;
        private FlowLayoutPanel flpCart = null!;
        private TextBox txtSearch = null!;
        private Label lblCartTotal = null!, lblCartCount = null!;
        private RoundedButton btnPlaceOrder = null!;

        // Tab Theo dõi đơn
        private FlowLayoutPanel flpOrders = null!;
        private Label lblOrderSummary = null!;

        private List<CategoryDto> _categories = new();
        private List<MenuItemDto> _allMenu = new();
        private List<ToppingDto> _toppings = new();
        private readonly List<CartLineItem> _cart = new();
        private int _selectedCategoryId = 0;

        public FrmCustomerMain()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await InitializeDataAsync();
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnMenuRefreshed += HandleMenuRefreshed;
            FormClosed += (s, e) =>
            {
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
                SignalRService.OnMenuRefreshed -= HandleMenuRefreshed;
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            Text = $"Đặt món tại bàn — {AppSession.CurrentTableName} | The UIT Coffee";
            ClientSize = new Size(1240, 740);
            MinimumSize = new Size(1060, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // ================= 1. TOP HEADER BAR =================
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };

            var lblBrand = new Label
            {
                Text = "THE UIT COFFEE",
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(22, 12),
                AutoSize = true
            };

            var lblSub = new Label
            {
                Text = $"{AppSession.CurrentTableName}  •  {user.FullName} ({user.DiemTichLuy} điểm CRM)",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 40),
                AutoSize = true
            };

            var btnSupport = new RoundedButton
            {
                Text = "Gọi phục vụ",
                Size = new Size(128, 38),
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(185, 108, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(718, 17)
            };
            btnSupport.Click += (s, e) =>
            {
                using var dlg = new FrmSupportDialog();
                dlg.ShowDialog(this);
            };

            var btnPay = new RoundedButton
            {
                Text = "Gọi thanh toán",
                Size = new Size(140, 38),
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(32, 86, 145),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(856, 17)
            };
            btnPay.Click += BtnRequestPayment_Click;

            var btnLeaveTable = new RoundedButton
            {
                Text = "Đổi bàn",
                Size = new Size(96, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(1006, 17)
            };
            btnLeaveTable.Click += BtnLeaveTable_Click;

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Size = new Size(104, 38),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(1112, 17)
            };
            btnLogout.Click += BtnLogout_Click;

            header.Controls.AddRange(new Control[] { lblBrand, lblSub, btnSupport, btnPay, btnLeaveTable, btnLogout });

            // ================= 2. TAB NAVIGATION BAR =================
            var tabBar = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.White };
            tabBar.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, tabBar.Height - 1, tabBar.Width, tabBar.Height - 1);
            };

            btnTabMenu = new RoundedButton
            {
                Text = "1. Thực đơn & Đặt món",
                Location = new Point(22, 8),
                Size = new Size(210, 38),
                BorderRadius = 9
            };
            btnTabMenu.Click += (s, e) => SwitchTab(true);

            btnTabTrack = new RoundedButton
            {
                Text = "2. Theo dõi trạng thái đơn",
                Location = new Point(244, 8),
                Size = new Size(235, 38),
                BorderRadius = 9
            };
            btnTabTrack.Click += async (s, e) =>
            {
                SwitchTab(false);
                await LoadMyOrdersAsync();
            };

            tabBar.Controls.AddRange(new Control[] { btnTabMenu, btnTabTrack });

            // ================= 3. VIEW 1: THỰC ĐƠN + GIỎ HÀNG =================
            pnlMenuView = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

            // Cột phải: Giỏ hàng
            var pnlCartHost = new Panel { Dock = DockStyle.Right, Width = 370, Padding = new Padding(10, 16, 18, 16), BackColor = CafeTheme.CreamBg };
            var cartCard = new RoundedPanel { Dock = DockStyle.Fill, BorderRadius = 14, FillColor = Color.White, BorderColor = CafeTheme.BorderNormal };

            var cartHeader = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Color.Transparent };
            cartHeader.Controls.Add(new Label
            {
                Text = $"GIỎ HÀNG ({AppSession.CurrentTableName})",
                Font = CafeTheme.FontSubHeading(11.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, 15),
                AutoSize = true
            });
            lblCartCount = new Label
            {
                Text = "0 món",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(220, 16),
                Size = new Size(105, 22)
            };
            cartHeader.Controls.Add(lblCartCount);

            var cartFooter = new Panel { Dock = DockStyle.Bottom, Height = 112, BackColor = Color.Transparent, Padding = new Padding(14) };
            cartFooter.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 12, 1, cartFooter.Width - 12, 1);
            };
            lblCartTotal = new Label
            {
                Text = "Tổng cộng: 0 đ",
                Font = CafeTheme.FontHeading(13.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(16, 12),
                Size = new Size(310, 30)
            };
            btnPlaceOrder = new RoundedButton
            {
                Text = "GỬI ĐƠN ĐẶT MÓN",
                Location = new Point(16, 52),
                Size = new Size(310, 46),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            btnPlaceOrder.Click += BtnPlaceOrder_Click;
            cartFooter.Controls.AddRange(new Control[] { lblCartTotal, btnPlaceOrder });

            flpCart = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(10, 4, 10, 4),
                BackColor = Color.White
            };

            cartCard.Controls.Add(flpCart);
            cartCard.Controls.Add(cartFooter);
            cartCard.Controls.Add(cartHeader);
            pnlCartHost.Controls.Add(cartCard);

            // Cột trái: Bộ lọc + Danh sách thẻ món
            var pnlMenuLeft = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 16, 8, 16), BackColor = CafeTheme.CreamBg };

            var filterBar = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Color.Transparent };

            var searchBox = new RoundedPanel
            {
                Location = new Point(0, 0),
                Size = new Size(360, 40),
                BorderRadius = 10,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            txtSearch = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = CafeTheme.FontBody(10f),
                PlaceholderText = "Tìm kiếm tên đồ uống, bánh ngọt...",
                Location = new Point(14, 10),
                Width = 330
            };
            txtSearch.TextChanged += (s, e) => RenderMenuItems();
            searchBox.Controls.Add(txtSearch);

            flpCategories = new FlowLayoutPanel
            {
                Location = new Point(0, 48),
                Size = new Size(820, 42),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };

            filterBar.Controls.AddRange(new Control[] { searchBox, flpCategories });

            flpMenuItems = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = CafeTheme.CreamBg,
                Padding = new Padding(0, 6, 0, 10)
            };

            pnlMenuLeft.Controls.Add(flpMenuItems);
            pnlMenuLeft.Controls.Add(filterBar);

            pnlMenuView.Controls.Add(pnlMenuLeft);
            pnlMenuView.Controls.Add(pnlCartHost);

            // ================= 4. VIEW 2: THEO DÕI TRẠNG THÁI ĐƠN =================
            pnlTrackView = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg, Padding = new Padding(22, 16, 22, 16), Visible = false };

            var trackTop = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.Transparent };
            lblOrderSummary = new Label
            {
                Text = "Danh sách đơn hàng của bàn hiện tại (cập nhật thời gian thực qua SignalR)",
                Font = CafeTheme.FontSubHeading(11f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 8),
                AutoSize = true
            };
            var btnRefreshTrack = new RoundedButton
            {
                Text = "Tải lại đơn",
                Size = new Size(115, 34),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(1080, 3)
            };
            btnRefreshTrack.Click += async (s, e) => await LoadMyOrdersAsync();
            trackTop.Controls.AddRange(new Control[] { lblOrderSummary, btnRefreshTrack });

            flpOrders = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = CafeTheme.CreamBg
            };

            pnlTrackView.Controls.Add(flpOrders);
            pnlTrackView.Controls.Add(trackTop);

            // Gắn các vùng vào Form
            Controls.Add(pnlMenuView);
            Controls.Add(pnlTrackView);
            Controls.Add(tabBar);
            Controls.Add(header);

            SwitchTab(true);
            RenderCart();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void SwitchTab(bool showMenu)
        {
            pnlMenuView.Visible = showMenu;
            pnlTrackView.Visible = !showMenu;

            btnTabMenu.NormalColor = showMenu ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg;
            btnTabMenu.HoverColor = showMenu ? CafeTheme.CoffeeHover : CafeTheme.BorderNormal;
            btnTabMenu.ForeColor = showMenu ? Color.White : CafeTheme.TextPrimary;

            btnTabTrack.NormalColor = !showMenu ? CafeTheme.CoffeePrimary : CafeTheme.CreamBg;
            btnTabTrack.HoverColor = !showMenu ? CafeTheme.CoffeeHover : CafeTheme.BorderNormal;
            btnTabTrack.ForeColor = !showMenu ? Color.White : CafeTheme.TextPrimary;

            btnTabMenu.Invalidate();
            btnTabTrack.Invalidate();
        }

        private async Task InitializeDataAsync()
        {
            var catRes = await ApiService.GetAsync<List<CategoryDto>>("api/menu/categories");
            var menuRes = await ApiService.GetAsync<List<MenuItemDto>>("api/menu/items");
            var topRes = await ApiService.GetAsync<List<ToppingDto>>("api/menu/toppings");

            if (catRes.Success && catRes.Data != null) _categories = catRes.Data;
            if (menuRes.Success && menuRes.Data != null) _allMenu = menuRes.Data;
            if (topRes.Success && topRes.Data != null) _toppings = topRes.Data;

            RenderCategories();
            RenderMenuItems();
            await LoadMyOrdersAsync();
        }

        private void RenderCategories()
        {
            flpCategories.Controls.Clear();
            flpCategories.Controls.Add(CreateCatButton(0, "Tất cả"));
            foreach (var c in _categories)
                flpCategories.Controls.Add(CreateCatButton(c.MaDM, c.TenDM));
        }

        private RoundedButton CreateCatButton(int id, string name)
        {
            bool active = _selectedCategoryId == id;
            var btn = new RoundedButton
            {
                Text = name,
                Size = new Size(Math.Max(92, name.Length * 9 + 28), 34),
                Margin = new Padding(0, 0, 8, 0),
                BorderRadius = 17,
                NormalColor = active ? CafeTheme.EspressoDark : Color.White,
                HoverColor = active ? CafeTheme.EspressoMid : CafeTheme.BorderNormal,
                ForeColor = active ? Color.White : CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = active ? 0f : 1f,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btn.Click += (s, e) =>
            {
                _selectedCategoryId = id;
                RenderCategories();
                RenderMenuItems();
            };
            return btn;
        }

        private void RenderMenuItems()
        {
            flpMenuItems.SuspendLayout();
            flpMenuItems.Controls.Clear();

            string kw = txtSearch.Text.Trim();
            var filtered = _allMenu.Where(m =>
                (_selectedCategoryId == 0 || m.MaDM == _selectedCategoryId) &&
                (string.IsNullOrEmpty(kw) || m.TenMon.Contains(kw, StringComparison.OrdinalIgnoreCase))
            ).ToList();

            if (filtered.Count == 0)
            {
                flpMenuItems.Controls.Add(new Label
                {
                    Text = "Không tìm thấy món phù hợp với từ khóa.",
                    Font = CafeTheme.FontBody(10.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Padding = new Padding(10, 20, 10, 10)
                });
            }
            else
            {
                foreach (var item in filtered)
                    flpMenuItems.Controls.Add(CreateMenuCard(item));
            }

            flpMenuItems.ResumeLayout();
        }

        private Panel CreateMenuCard(MenuItemDto item)
        {
            Color catColor = (item.MaDM % 4) switch
            {
                1 => CafeTheme.EspressoMid,
                2 => CafeTheme.CaramelAccent,
                3 => CafeTheme.SuccessGreen,
                _ => CafeTheme.WarningAmber
            };

            var card = new RoundedPanel
            {
                Size = new Size(192, 198),
                Margin = new Padding(0, 0, 14, 14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            // Banner minh họa món theo danh mục
            var banner = new Panel { Location = new Point(10, 10), Size = new Size(172, 62), BackColor = catColor };
            banner.Controls.Add(new Label
            {
                Text = item.TenDM.ToUpper(),
                Font = new Font("Segoe UI Semibold", 8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(245, 240, 235),
                Location = new Point(10, 8),
                AutoSize = true
            });
            banner.Controls.Add(new Label
            {
                Text = $"{item.DonGia:N0} đ",
                Font = CafeTheme.FontHeading(12f),
                ForeColor = Color.White,
                Location = new Point(10, 30),
                AutoSize = true
            });

            var lblName = new Label
            {
                Text = item.TenMon,
                Font = CafeTheme.FontBodyBold(10.2f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(12, 82),
                Size = new Size(168, 48)
            };

            var btnChoose = new RoundedButton
            {
                Text = "+ Chọn & Topping",
                Location = new Point(12, 144),
                Size = new Size(168, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnChoose.Click += (s, e) =>
            {
                using var dlg = new FrmCustomizeItem(item, _toppings);
                if (dlg.ShowDialog(this) == DialogResult.OK && dlg.ResultItem != null)
                {
                    _cart.Add(dlg.ResultItem);
                    RenderCart();
                }
            };

            card.Controls.AddRange(new Control[] { banner, lblName, btnChoose });
            return card;
        }

        private void RenderCart()
        {
            flpCart.SuspendLayout();
            flpCart.Controls.Clear();

            if (_cart.Count == 0)
            {
                flpCart.Controls.Add(new Label
                {
                    Text = "Chưa có món nào trong giỏ.\nHãy chọn đồ uống ở thực đơn bên trái!",
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    Size = new Size(310, 60),
                    Padding = new Padding(8, 18, 8, 8)
                });
            }
            else
            {
                for (int i = 0; i < _cart.Count; i++)
                {
                    int idx = i;
                    var line = _cart[idx];

                    var row = new RoundedPanel
                    {
                        Size = new Size(314, 92),
                        Margin = new Padding(0, 0, 0, 8),
                        BorderRadius = 10,
                        FillColor = CafeTheme.SoftInputBg,
                        BorderColor = CafeTheme.BorderNormal
                    };

                    row.Controls.Add(new Label
                    {
                        Text = $"{line.TenMon}  x{line.SoLuong}",
                        Font = CafeTheme.FontBodyBold(9.6f),
                        ForeColor = CafeTheme.TextPrimary,
                        Location = new Point(10, 8),
                        Size = new Size(215, 22)
                    });

                    row.Controls.Add(new Label
                    {
                        Text = $"{line.LineTotal:N0} đ",
                        Font = CafeTheme.FontBodyBold(9.4f),
                        ForeColor = CafeTheme.CoffeePrimary,
                        TextAlign = ContentAlignment.MiddleRight,
                        Location = new Point(220, 8),
                        Size = new Size(84, 22)
                    });

                    row.Controls.Add(new Label
                    {
                        Text = line.SummaryText,
                        Font = CafeTheme.FontSmall(8.2f),
                        ForeColor = CafeTheme.TextSecondary,
                        Location = new Point(10, 32),
                        Size = new Size(294, 26)
                    });

                    var btnDec = new Button { Text = "-", Location = new Point(10, 60), Size = new Size(28, 24), FlatStyle = FlatStyle.Flat };
                    var btnInc = new Button { Text = "+", Location = new Point(42, 60), Size = new Size(28, 24), FlatStyle = FlatStyle.Flat };
                    var btnDel = new LinkLabel { Text = "Xóa", Location = new Point(268, 63), AutoSize = true, LinkColor = CafeTheme.DangerRed };

                    btnDec.Click += (s, e) => { if (line.SoLuong > 1) line.SoLuong--; else _cart.RemoveAt(idx); RenderCart(); };
                    btnInc.Click += (s, e) => { line.SoLuong++; RenderCart(); };
                    btnDel.Click += (s, e) => { _cart.RemoveAt(idx); RenderCart(); };

                    row.Controls.AddRange(new Control[] { btnDec, btnInc, btnDel });
                    flpCart.Controls.Add(row);
                }
            }

            int totalQty = _cart.Sum(x => x.SoLuong);
            decimal totalMoney = _cart.Sum(x => x.LineTotal);
            lblCartCount.Text = $"{totalQty} ly/món";
            lblCartTotal.Text = $"Tổng cộng: {totalMoney:N0} đ";
            btnPlaceOrder.Enabled = _cart.Count > 0;

            flpCart.ResumeLayout();
        }

        private async void BtnPlaceOrder_Click(object? sender, EventArgs e)
        {
            if (_cart.Count == 0) return;

            btnPlaceOrder.Enabled = false;
            btnPlaceOrder.Text = "Đang gửi đơn...";
            try
            {
                var req = new PlaceOrderRequest
                {
                    MaBan = AppSession.CurrentTableId!.Value,
                    MaKH = AppSession.CurrentUser!.UserId,
                    Items = _cart.Select(c => new CartItemRequest
                    {
                        MaMon = c.MaMon,
                        SoLuong = c.SoLuong,
                        Size = c.Size,
                        MucDa = c.MucDa,
                        MucDuong = c.MucDuong,
                        ToppingIds = c.SelectedToppings.Select(t => t.MaTopping).ToList(),
                        GhiChuThem = c.GhiChuThem
                    }).ToList()
                };

                var res = await ApiService.PostAsync<PlaceOrderRequest, OrderDto>("api/orders/place", req);
                if (!res.Success)
                {
                    MessageBox.Show(res.Message, "Không thể đặt món", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _cart.Clear();
                RenderCart();
                MessageBox.Show(res.Message, "Đặt món thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);

                // UC07: Tự động chuyển sang màn hình Theo dõi trạng thái đơn
                SwitchTab(false);
                await LoadMyOrdersAsync();
            }
            finally
            {
                btnPlaceOrder.Text = "GỬI ĐƠN ĐẶT MÓN";
                btnPlaceOrder.Enabled = _cart.Count > 0;
            }
        }

        private async Task LoadMyOrdersAsync()
        {
            var res = await ApiService.GetAsync<List<OrderDto>>($"api/orders/by-table/{AppSession.CurrentTableId}");
            if (!res.Success || res.Data == null) return;

            var orders = res.Data;
            int activeCount = orders.Count(o => o.TrangThaiDon != OrderStatus.DaHuy);
            btnTabTrack.Text = $"2. Theo dõi trạng thái đơn ({activeCount})";

            flpOrders.SuspendLayout();
            flpOrders.Controls.Clear();

            if (orders.Count == 0)
            {
                flpOrders.Controls.Add(new Label
                {
                    Text = "Bàn hiện chưa gửi đơn đặt món nào. Hãy chuyển sang tab Thực đơn để gọi món!",
                    Font = CafeTheme.FontBody(10.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Padding = new Padding(8, 20, 8, 8)
                });
            }
            else
            {
                foreach (var order in orders)
                    flpOrders.Controls.Add(CreateOrderTrackCard(order));
            }

            flpOrders.ResumeLayout();
        }

        private Panel CreateOrderTrackCard(OrderDto order)
        {
            var (statusLabel, badgeColor, stepIndex) = order.TrangThaiDon switch
            {
                OrderStatus.ChoXacNhan => ("CHỜ QUẦY XÁC NHẬN", CafeTheme.WarningAmber, 1),
                OrderStatus.DangPhaChe => ("ĐANG PHA CHẾ", CafeTheme.InfoBlue, 2),
                OrderStatus.DaHoanThanh => ("ĐÃ HOÀN THÀNH - ĐANG MANG RA BÀN", CafeTheme.SuccessGreen, 3),
                OrderStatus.DaHuy => ("ĐÃ HỦY", CafeTheme.DangerRed, 0),
                _ => (order.TrangThaiDon, CafeTheme.TextSecondary, 0)
            };

            int cardH = 128 + order.Items.Count * 36;
            var card = new RoundedPanel
            {
                Size = new Size(1160, cardH),
                Margin = new Padding(0, 0, 0, 14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            card.Controls.Add(new Label
            {
                Text = $"Đơn hàng #{order.MaHD}  •  Đặt lúc {order.NgayLap:HH:mm:ss dd/MM/yyyy}",
                Font = CafeTheme.FontHeading(11.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(20, 16),
                AutoSize = true
            });

            var badge = new Label
            {
                Text = statusLabel,
                Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = badgeColor,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(840, 14),
                Size = new Size(300, 28)
            };
            card.Controls.Add(badge);

            // Thanh tiến độ 3 bước
            string[] steps = { "1. Chờ xác nhận", "2. Đang pha chế", "3. Đã hoàn thành" };
            for (int i = 0; i < 3; i++)
            {
                bool reached = stepIndex >= (i + 1);
                var lblStep = new Label
                {
                    Text = steps[i],
                    Font = CafeTheme.FontBodyBold(9f),
                    ForeColor = reached ? Color.White : CafeTheme.TextSecondary,
                    BackColor = reached ? CafeTheme.SuccessGreen : CafeTheme.CreamBg,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Location = new Point(20 + i * 210, 50),
                    Size = new Size(195, 28)
                };
                card.Controls.Add(lblStep);
            }

            // Chi tiết từng món
            int iy = 88;
            foreach (var item in order.Items)
            {
                card.Controls.Add(new Label
                {
                    Text = $"• {item.TenMon}  x{item.SoLuong}   ({item.GhiChu})",
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(24, iy),
                    Size = new Size(920, 26)
                });
                card.Controls.Add(new Label
                {
                    Text = $"{item.ThanhTien:N0} đ",
                    Font = CafeTheme.FontBodyBold(9.5f),
                    ForeColor = CafeTheme.CoffeePrimary,
                    TextAlign = ContentAlignment.MiddleRight,
                    Location = new Point(960, iy),
                    Size = new Size(180, 26)
                });
                iy += 34;
            }

            // Tổng tiền + Nút Yêu cầu hủy món (UC08)
            card.Controls.Add(new Label
            {
                Text = $"Tổng đơn: {order.TongTien:N0} đ",
                Font = CafeTheme.FontHeading(11.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(20, cardH - 36),
                AutoSize = true
            });

            if (order.TrangThaiDon == OrderStatus.ChoXacNhan)
            {
                var btnCancel = new RoundedButton
                {
                    Text = "Yêu cầu hủy đơn",
                    Location = new Point(980, cardH - 42),
                    Size = new Size(160, 34),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48),
                    Font = CafeTheme.FontBodyBold(9f)
                };
                btnCancel.Click += async (s, e) =>
                {
                    if (MessageBox.Show($"Bạn có chắc muốn hủy đơn hàng #{order.MaHD}?", "Xác nhận hủy đơn",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                    var res = await ApiService.PostAsync<object, string>($"api/orders/cancel-by-customer/{order.MaHD}", new { });
                    MessageBox.Show(res.Message, res.Success ? "Đã hủy đơn" : "Không thể hủy",
                        MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    await LoadMyOrdersAsync();
                };
                card.Controls.Add(btnCancel);
            }

            return card;
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (evt.MaBan != AppSession.CurrentTableId) return;

            BeginInvoke(async () => await LoadMyOrdersAsync());
        }

        private void HandleMenuRefreshed()
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () => await InitializeDataAsync());
        }

        private async void BtnRequestPayment_Click(object? sender, EventArgs e)
        {
            var res = await ApiService.PostAsync<object, string>($"api/tables/request-payment/{AppSession.CurrentTableId}", new { });
            MessageBox.Show(res.Message, res.Success ? "Yêu cầu thanh toán" : "Thông báo",
                MessageBoxButtons.OK, res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private async void BtnLeaveTable_Click(object? sender, EventArgs e)
        {
            var res = await ApiService.PostAsync<object, string>($"api/tables/release/{AppSession.CurrentTableId}", new { });
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Không thể rời bàn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private async void BtnLogout_Click(object? sender, EventArgs e)
        {
            // Nếu chưa đặt món nào thì tự giải phóng bàn trước khi đăng xuất
            await ApiService.PostAsync<object, string>($"api/tables/release/{AppSession.CurrentTableId}", new { });
            DialogResult = DialogResult.Abort;
            Close();
        }
    }
}