using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Customer
{
    public class CartLineItem
    {
        public int MaMon { get; set; }
        public string TenMon { get; set; } = string.Empty;
        public decimal BasePrice { get; set; }
        public int SoLuong { get; set; } = 1;
        public string Size { get; set; } = "M";
        public string MucDa { get; set; } = "100% đá";
        public string MucDuong { get; set; } = "100% đường";
        public List<ToppingDto> SelectedToppings { get; set; } = new();
        public string GhiChuThem { get; set; } = string.Empty;

        public decimal SizeExtra => Size.Equals("L", StringComparison.OrdinalIgnoreCase) ? 5000m : 0m;
        public decimal ToppingTotal => SelectedToppings.Sum(t => t.DonGia);
        public decimal UnitTotal => BasePrice + SizeExtra + ToppingTotal;
        public decimal LineTotal => UnitTotal * SoLuong;

        public string SummaryText
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(Size))
                    parts.Add($"Size {Size}");
                if (!string.IsNullOrWhiteSpace(MucDa))
                    parts.Add(MucDa);
                if (!string.IsNullOrWhiteSpace(MucDuong))
                    parts.Add(MucDuong);
                if (SelectedToppings.Count > 0)
                    parts.Add("+" + string.Join(", ", SelectedToppings.Select(t => t.TenTopping)));
                if (!string.IsNullOrWhiteSpace(GhiChuThem))
                    parts.Add($"({GhiChuThem})");
                return parts.Count > 0 ? string.Join(" • ", parts) : "Tiêu chuẩn";
            }
        }
    }

    public class FrmCustomizeItem : Form
    {
        private readonly MenuItemDto _item;
        private readonly List<ToppingDto> _compatibleToppings;
        private readonly bool _isBakery;

        private RadioButton? radSizeM, radSizeL;
        private ComboBox cboOpt1 = null!, cboOpt2 = null!;
        private readonly List<(CheckBox Check, ToppingDto Topping)> _toppingChecks = new();
        private ModernTextBox txtNote = null!;
        private Label lblQty = null!, lblTotal = null!;
        private int _qty = 1;

        public CartLineItem? ResultItem { get; private set; }

        public FrmCustomizeItem(MenuItemDto item, List<ToppingDto> allToppings)
        {
            _item = item;
            _isBakery = item.TenDM.Contains("Bánh", StringComparison.OrdinalIgnoreCase)
                     || item.TenMon.StartsWith("Bánh ", StringComparison.OrdinalIgnoreCase);

            // Chỉ lấy các topping thực sự phù hợp với danh mục của món đang chọn
            _compatibleToppings = allToppings
                .Where(t => t.CategoryIds != null && t.CategoryIds.Count > 0 && t.CategoryIds.Contains(item.MaDM))
                .ToList();

            DoubleBuffered = true;
            BuildUI();
            RecalcTotal();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = $"Tùy chỉnh món — {_item.TenMon}";
            ClientSize = new Size(496, _isBakery ? 556 : 616);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // Header Espresso
            var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = _item.TenMon,
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(24, 12),
                Size = new Size(448, 28)
            });
            header.Controls.Add(new Label
            {
                Text = $"{_item.TenDM}  •  Giá tiêu chuẩn: {_item.DonGia:N0} đ",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(24, 43),
                Size = new Size(448, 20)
            });

            // Wrapper có Padding để card luôn giãn khít đẹp ở mọi mức DPI (không bao giờ đè viền dưới)
            var bodyHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(20, 16, 20, 16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            // Khu vực nút dưới cùng (Dock = Bottom để luôn nằm gọn trong card ở 100%/125%/150% DPI)
            var bottomArea = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 104,
                BackColor = Color.Transparent
            };

            var qtyBar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Color.Transparent };
            var btnMinus = new RoundedButton
            {
                Text = "−",
                Location = new Point(0, 3),
                Size = new Size(40, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.CaramelAccent,
                ForeColor = CafeTheme.EspressoDark,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold)
            };
            lblQty = new Label
            {
                Text = "1",
                Font = CafeTheme.FontHeading(13f),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(44, 3),
                Size = new Size(44, 38)
            };
            var btnPlus = new RoundedButton
            {
                Text = "+",
                Location = new Point(92, 3),
                Size = new Size(40, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.CaramelAccent,
                ForeColor = CafeTheme.EspressoDark,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold)
            };

            btnMinus.Click += (s, e) => { if (_qty > 1) { _qty--; lblQty.Text = _qty.ToString(); RecalcTotal(); } };
            btnPlus.Click += (s, e) => { if (_qty < 50) { _qty++; lblQty.Text = _qty.ToString(); RecalcTotal(); } };

            lblTotal = new Label
            {
                Font = CafeTheme.FontHeading(13.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                TextAlign = ContentAlignment.MiddleRight,
                Dock = DockStyle.Right,
                Width = 250
            };
            qtyBar.Controls.AddRange(new Control[] { btnMinus, lblQty, btnPlus, lblTotal });

            var btnAdd = new RoundedButton
            {
                Text = "THÊM VÀO GIỎ HÀNG",
                Dock = DockStyle.Bottom,
                Height = 46,
                BorderRadius = 10,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
            };
            btnAdd.Click += BtnAdd_Click;

            bottomArea.Controls.Add(btnAdd);
            bottomArea.Controls.Add(qtyBar);

            // Nội dung tùy chọn phía trên (AutoScroll nếu DPI cực lớn)
            var formContent = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.Transparent
            };

            int x = 0, y = 2, fullW = 416;

            if (!_isBakery)
            {
                // 1. Kích cỡ cho đồ uống
                formContent.Controls.Add(new Label { Text = "Kích cỡ (Size)", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
                radSizeM = new RadioButton { Text = "Size M (Tiêu chuẩn)", Checked = true, Location = new Point(x, y + 26), AutoSize = true };
                radSizeL = new RadioButton { Text = "Size L (+5.000 đ)", Location = new Point(x + 206, y + 26), AutoSize = true };
                radSizeM.CheckedChanged += (s, e) => RecalcTotal();
                radSizeL.CheckedChanged += (s, e) => RecalcTotal();
                formContent.Controls.AddRange(new Control[] { radSizeM, radSizeL });
                y += 62;

                // 2. Mức đá & Mức đường
                formContent.Controls.Add(new Label { Text = "Mức đá", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
                cboOpt1 = new ComboBox { Location = new Point(x, y + 24), Width = 196, DropDownStyle = ComboBoxStyle.DropDownList };
                cboOpt1.Items.AddRange(new object[] { "100% đá", "70% đá", "50% đá", "Ít đá", "Không đá", "Uống nóng" });
                cboOpt1.SelectedIndex = 0;

                formContent.Controls.Add(new Label { Text = "Mức đường", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x + 216, y), AutoSize = true });
                cboOpt2 = new ComboBox { Location = new Point(x + 216, y + 24), Width = 196, DropDownStyle = ComboBoxStyle.DropDownList };
                cboOpt2.Items.AddRange(new object[] { "100% đường", "70% đường", "50% đường", "30% đường", "Không đường" });
                cboOpt2.SelectedIndex = 0;
                formContent.Controls.AddRange(new Control[] { cboOpt1, cboOpt2 });
                y += 68;
            }
            else
            {
                // Tùy chọn riêng cho Bánh ngọt (không hiển thị Đá / Đường / Size ly)
                formContent.Controls.Add(new Label { Text = "Cách phục vụ bánh", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x, y), AutoSize = true });
                cboOpt1 = new ComboBox { Location = new Point(x, y + 24), Width = 196, DropDownStyle = ComboBoxStyle.DropDownList };
                cboOpt1.Items.AddRange(new object[] { "Để mát chuẩn vị", "Làm nóng nhẹ bánh" });
                cboOpt1.SelectedIndex = 0;

                formContent.Controls.Add(new Label { Text = "Hình thức phục vụ", Font = CafeTheme.FontBodyBold(9.5f), ForeColor = CafeTheme.TextPrimary, Location = new Point(x + 216, y), AutoSize = true });
                cboOpt2 = new ComboBox { Location = new Point(x + 216, y + 24), Width = 196, DropDownStyle = ComboBoxStyle.DropDownList };
                cboOpt2.Items.AddRange(new object[] { "Dùng tại bàn (đĩa + nĩa)", "Đóng hộp mang về" });
                cboOpt2.SelectedIndex = 0;
                formContent.Controls.AddRange(new Control[] { cboOpt1, cboOpt2 });
                y += 68;
            }

            // 3. Topping phù hợp theo danh mục món
            string toppingTitle = _isBakery
                ? "Sốt & Kem ăn kèm bánh (tùy chọn)"
                : $"Thêm Topping cho {_item.TenDM} (tùy chọn)";

            formContent.Controls.Add(new Label
            {
                Text = toppingTitle,
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(x, y),
                AutoSize = true
            });

            var flpToppings = new FlowLayoutPanel
            {
                Location = new Point(x, y + 24),
                Size = new Size(fullW, 134),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = CafeTheme.SoftInputBg,
                Padding = new Padding(10, 6, 10, 6)
            };

            if (_compatibleToppings.Count == 0)
            {
                flpToppings.Controls.Add(new Label
                {
                    Text = "Món thuộc danh mục này không có topping đi kèm.",
                    Font = CafeTheme.FontSmall(9f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Padding = new Padding(4, 10, 4, 4)
                });
            }
            else
            {
                foreach (var tp in _compatibleToppings)
                {
                    var chk = new CheckBox
                    {
                        Text = $"{tp.TenTopping}  (+{tp.DonGia:N0} đ)",
                        AutoSize = true,
                        Font = CafeTheme.FontBody(9.5f),
                        ForeColor = CafeTheme.TextPrimary,
                        Margin = new Padding(2, 4, 2, 4),
                        Cursor = Cursors.Hand
                    };
                    chk.CheckedChanged += (s, e) => RecalcTotal();
                    _toppingChecks.Add((chk, tp));
                    flpToppings.Controls.Add(chk);
                }
            }
            formContent.Controls.Add(flpToppings);

            // 4. Ghi chú riêng
            y += 170;
            formContent.Controls.Add(new Label
            {
                Text = _isBakery ? "Ghi chú thêm cho quầy" : "Ghi chú riêng cho pha chế",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(x, y),
                AutoSize = true
            });
            txtNote = new ModernTextBox
            {
                Location = new Point(x, y + 24),
                Size = new Size(fullW, 42),
                Placeholder = _isBakery ? "VD: Cắt đôi bánh, lấy thêm muỗng..." : "VD: Ít sữa đặc, để riêng đá..."
            };
            formContent.Controls.Add(txtNote);

            card.Controls.Add(formContent);
            card.Controls.Add(bottomArea);
            bodyHost.Controls.Add(card);

            Controls.Add(bodyHost);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void BtnAdd_Click(object? sender, EventArgs e)
        {
            ResultItem = new CartLineItem
            {
                MaMon = _item.MaMon,
                TenMon = _item.TenMon,
                BasePrice = _item.DonGia,
                SoLuong = _qty,
                Size = _isBakery ? string.Empty : (radSizeL?.Checked == true ? "L" : "M"),
                MucDa = cboOpt1.SelectedItem?.ToString() ?? string.Empty,
                MucDuong = cboOpt2.SelectedItem?.ToString() ?? string.Empty,
                SelectedToppings = _toppingChecks.Where(t => t.Check.Checked).Select(t => t.Topping).ToList(),
                GhiChuThem = txtNote.Value.Replace('|', '/').Trim()
            };
            DialogResult = DialogResult.OK;
            Close();
        }

        private void RecalcTotal()
        {
            decimal sizeExtra = (!_isBakery && radSizeL?.Checked == true) ? 5000m : 0m;
            decimal unit = _item.DonGia + sizeExtra +
                           _toppingChecks.Where(t => t.Check.Checked).Sum(t => t.Topping.DonGia);
            lblTotal.Text = $"Thành tiền: {unit * _qty:N0} đ";
        }
    }
}
