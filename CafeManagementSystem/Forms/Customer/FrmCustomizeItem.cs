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

        public decimal SizeExtra => Size == "L" ? 5000m : 0m;
        public decimal ToppingTotal => SelectedToppings.Sum(t => t.DonGia);
        public decimal UnitTotal => BasePrice + SizeExtra + ToppingTotal;
        public decimal LineTotal => UnitTotal * SoLuong;

        public string SummaryText
        {
            get
            {
                var parts = new List<string> { $"Size {Size}", MucDa, MucDuong };
                if (SelectedToppings.Count > 0)
                    parts.Add("+" + string.Join(", ", SelectedToppings.Select(t => t.TenTopping)));
                if (!string.IsNullOrWhiteSpace(GhiChuThem))
                    parts.Add($"({GhiChuThem})");
                return string.Join(" • ", parts);
            }
        }
    }

    public class FrmCustomizeItem : Form
    {
        private readonly MenuItemDto _item;
        private readonly List<ToppingDto> _toppings;

        private RadioButton radSizeM = null!, radSizeL = null!;
        private ComboBox cboIce = null!, cboSugar = null!;
        private readonly List<(CheckBox Check, ToppingDto Topping)> _toppingChecks = new();
        private ModernTextBox txtNote = null!;
        private Label lblQty = null!, lblTotal = null!;
        private int _qty = 1;

        public CartLineItem? ResultItem { get; private set; }

        public FrmCustomizeItem(MenuItemDto item, List<ToppingDto> toppings)
        {
            _item = item;
            _toppings = toppings;
            DoubleBuffered = true;
            BuildUI();
            RecalcTotal();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = $"Tùy chỉnh món — {_item.TenMon}";
            ClientSize = new Size(470, 560);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // Header
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = _item.TenMon,
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = Color.White,
                Location = new Point(24, 12),
                Size = new Size(420, 28)
            });
            header.Controls.Add(new Label
            {
                Text = $"{_item.TenDM}  •  Giá tiêu chuẩn: {_item.DonGia:N0} đ",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(24, 42),
                Size = new Size(420, 20)
            });

            var card = new RoundedPanel
            {
                Location = new Point(20, 88),
                Size = new Size(430, 452),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            int x = 22, y = 18;

            // Kích cỡ
            card.Controls.Add(new Label { Text = "Kích cỡ (Size)", Font = CafeTheme.FontBodyBold(9.5f), Location = new Point(x, y), AutoSize = true });
            radSizeM = new RadioButton { Text = "Size M (Tiêu chuẩn)", Checked = true, Location = new Point(x, y + 26), AutoSize = true };
            radSizeL = new RadioButton { Text = "Size L (+5.000 đ)", Location = new Point(x + 195, y + 26), AutoSize = true };
            radSizeM.CheckedChanged += (s, e) => RecalcTotal();
            radSizeL.CheckedChanged += (s, e) => RecalcTotal();
            card.Controls.AddRange(new Control[] { radSizeM, radSizeL });

            // Mức đá & Mức đường
            y += 66;
            card.Controls.Add(new Label { Text = "Mức đá", Font = CafeTheme.FontBodyBold(9.5f), Location = new Point(x, y), AutoSize = true });
            cboIce = new ComboBox { Location = new Point(x, y + 24), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            cboIce.Items.AddRange(new object[] { "100% đá", "70% đá", "50% đá", "Không đá" });
            cboIce.SelectedIndex = 0;

            card.Controls.Add(new Label { Text = "Mức đường", Font = CafeTheme.FontBodyBold(9.5f), Location = new Point(x + 205, y), AutoSize = true });
            cboSugar = new ComboBox { Location = new Point(x + 205, y + 24), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            cboSugar.Items.AddRange(new object[] { "100% đường", "70% đường", "50% đường", "30% đường", "Không đường" });
            cboSugar.SelectedIndex = 0;
            card.Controls.AddRange(new Control[] { cboIce, cboSugar });

            // Danh sách Topping
            y += 68;
            card.Controls.Add(new Label { Text = "Thêm Topping (tùy chọn)", Font = CafeTheme.FontBodyBold(9.5f), Location = new Point(x, y), AutoSize = true });
            var flpToppings = new FlowLayoutPanel
            {
                Location = new Point(x, y + 24),
                Size = new Size(386, 102),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = CafeTheme.SoftInputBg,
                Padding = new Padding(8, 6, 8, 6)
            };

            foreach (var tp in _toppings)
            {
                var chk = new CheckBox
                {
                    Text = $"{tp.TenTopping}  (+{tp.DonGia:N0} đ)",
                    AutoSize = true,
                    Font = CafeTheme.FontBody(9.5f),
                    Margin = new Padding(2, 4, 2, 4)
                };
                chk.CheckedChanged += (s, e) => RecalcTotal();
                _toppingChecks.Add((chk, tp));
                flpToppings.Controls.Add(chk);
            }
            card.Controls.Add(flpToppings);

            // Ghi chú thêm
            y += 136;
            card.Controls.Add(new Label { Text = "Ghi chú riêng cho pha chế", Font = CafeTheme.FontBodyBold(9.5f), Location = new Point(x, y), AutoSize = true });
            txtNote = new ModernTextBox { Location = new Point(x, y + 24), Size = new Size(386, 40), Placeholder = "VD: Ít sữa đặc, để riêng đá..." };
            card.Controls.Add(txtNote);

            // Số lượng & Tổng tiền
            y += 78;
            var btnMinus = new RoundedButton { Text = "-", Location = new Point(x, y), Size = new Size(38, 38), NormalColor = CafeTheme.BorderNormal, HoverColor = CafeTheme.CaramelAccent, ForeColor = CafeTheme.TextPrimary };
            lblQty = new Label { Text = "1", Font = CafeTheme.FontHeading(13f), TextAlign = ContentAlignment.MiddleCenter, Location = new Point(x + 42, y), Size = new Size(44, 38) };
            var btnPlus = new RoundedButton { Text = "+", Location = new Point(x + 90, y), Size = new Size(38, 38), NormalColor = CafeTheme.BorderNormal, HoverColor = CafeTheme.CaramelAccent, ForeColor = CafeTheme.TextPrimary };

            btnMinus.Click += (s, e) => { if (_qty > 1) { _qty--; lblQty.Text = _qty.ToString(); RecalcTotal(); } };
            btnPlus.Click += (s, e) => { if (_qty < 50) { _qty++; lblQty.Text = _qty.ToString(); RecalcTotal(); } };

            lblTotal = new Label
            {
                Font = CafeTheme.FontHeading(13.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(x + 140, y),
                Size = new Size(246, 38)
            };
            card.Controls.AddRange(new Control[] { btnMinus, lblQty, btnPlus, lblTotal });

            // Nút thêm vào giỏ
            y += 50;
            var btnAdd = new RoundedButton
            {
                Text = "THÊM VÀO GIỎ HÀNG",
                Location = new Point(x, y),
                Size = new Size(386, 44),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
            };
            btnAdd.Click += (s, e) =>
            {
                ResultItem = new CartLineItem
                {
                    MaMon = _item.MaMon,
                    TenMon = _item.TenMon,
                    BasePrice = _item.DonGia,
                    SoLuong = _qty,
                    Size = radSizeL.Checked ? "L" : "M",
                    MucDa = cboIce.SelectedItem?.ToString() ?? "100% đá",
                    MucDuong = cboSugar.SelectedItem?.ToString() ?? "100% đường",
                    SelectedToppings = _toppingChecks.Where(t => t.Check.Checked).Select(t => t.Topping).ToList(),
                    GhiChuThem = txtNote.Value.Trim()
                };
                DialogResult = DialogResult.OK;
                Close();
            };
            card.Controls.Add(btnAdd);

            Controls.Add(card);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void RecalcTotal()
        {
            decimal unit = _item.DonGia + (radSizeL.Checked ? 5000m : 0m) +
                           _toppingChecks.Where(t => t.Check.Checked).Sum(t => t.Topping.DonGia);
            lblTotal.Text = $"Thành tiền: {unit * _qty:N0} đ";
        }
    }
}