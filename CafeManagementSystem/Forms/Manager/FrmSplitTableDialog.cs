using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class FrmSplitTableDialog : Form
    {
        private readonly TableOverviewDto _sourceTable;
        private readonly List<TableOverviewDto> _emptyTables;
        private ComboBox cboTargetTable = null!;
        private DataGridView dgvItems = null!;
        private Label lblSummary = null!;
        private RoundedButton btnConfirm = null!;
        private readonly List<OrderItemDto> _items = new();

        public FrmSplitTableDialog(TableOverviewDto sourceTable, List<OrderDto> sourceOrders, List<TableOverviewDto> emptyTables)
        {
            _sourceTable = sourceTable;
            _emptyTables = emptyTables;
            _items.AddRange(sourceOrders.SelectMany(o => o.Items));

            DoubleBuffered = true;
            BuildUI();
            PopulateGrid();
        }

        private void BuildUI()
        {
            SuspendLayout();

            Text = $"Tách bàn từ {_sourceTable.TenBan} — The UIT Coffee";
            ClientSize = new Size(720, 520);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = new Panel { Dock = DockStyle.Top, Height = 68, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = $"TÁCH BÀN TỪ {_sourceTable.TenBan.ToUpper()}",
                Font = CafeTheme.FontHeading(14f),
                ForeColor = Color.White,
                Location = new Point(22, 11),
                AutoSize = true
            });
            header.Controls.Add(new Label
            {
                Text = "Chọn các món và số lượng cần tách sang một bàn trống khác",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 40),
                AutoSize = true
            });

            var card = new RoundedPanel
            {
                Location = new Point(18, 84),
                Size = new Size(684, 418),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            card.Controls.Add(new Label
            {
                Text = "Bàn trống đích:",
                Font = CafeTheme.FontBodyBold(9.8f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(18, 20),
                AutoSize = true
            });

            cboTargetTable = new ComboBox
            {
                Location = new Point(136, 16),
                Width = 220,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = CafeTheme.FontBody(10f),
                DataSource = _emptyTables,
                DisplayMember = nameof(TableOverviewDto.TenBan),
                ValueMember = nameof(TableOverviewDto.MaBan)
            };
            card.Controls.Add(cboTargetTable);

            dgvItems = new DataGridView
            {
                Location = new Point(18, 56),
                Size = new Size(648, 276),
                BackgroundColor = CafeTheme.SoftInputBg,
                BorderStyle = BorderStyle.FixedSingle,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                EnableHeadersVisualStyles = false,
                Font = CafeTheme.FontSmall(9.2f)
            };
            dgvItems.ColumnHeadersDefaultCellStyle.BackColor = CafeTheme.EspressoDark;
            dgvItems.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            dgvItems.ColumnHeadersDefaultCellStyle.Font = CafeTheme.FontBodyBold(9.2f);
            dgvItems.ColumnHeadersHeight = 34;
            dgvItems.RowTemplate.Height = 34;

            dgvItems.Columns.Add(new DataGridViewCheckBoxColumn { Name = "ColPick", HeaderText = "Tách", FillWeight = 10 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColName", HeaderText = "Món & Ghi chú", FillWeight = 48, ReadOnly = true });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColAvail", HeaderText = "Hiện có", FillWeight = 12, ReadOnly = true });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColQty", HeaderText = "SL tách", FillWeight = 13 });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColPrice", HeaderText = "Đơn giá", FillWeight = 17, ReadOnly = true });

            dgvItems.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (dgvItems.IsCurrentCellDirty && dgvItems.CurrentCell is DataGridViewCheckBoxCell)
                    dgvItems.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            dgvItems.CellValueChanged += (s, e) =>
            {
                if (e.RowIndex >= 0)
                {
                    ValidateRow(e.RowIndex);
                    UpdateSummary();
                }
            };
            card.Controls.Add(dgvItems);

            lblSummary = new Label
            {
                Text = "Đã chọn: 0 món (0 đ)",
                Font = CafeTheme.FontBodyBold(10f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(18, 344),
                Size = new Size(360, 26),
                AutoEllipsis = true,
                UseMnemonic = false
            };
            card.Controls.Add(lblSummary);

            btnConfirm = new RoundedButton
            {
                Text = "XÁC NHẬN TÁCH BÀN",
                Location = new Point(386, 354),
                Size = new Size(192, 44),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9.8f)
            };
            btnConfirm.Click += async (s, e) => await ConfirmSplitAsync();

            var btnCancel = new RoundedButton
            {
                Text = "Hủy",
                Location = new Point(586, 354),
                Size = new Size(80, 44),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnCancel.Click += (s, e) => Close();

            card.Controls.AddRange(new Control[] { btnConfirm, btnCancel });
            Controls.AddRange(new Control[] { card, header });

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void PopulateGrid()
        {
            dgvItems.Rows.Clear();
            foreach (var it in _items)
            {
                string title = string.IsNullOrWhiteSpace(it.GhiChu) ? it.TenMon : $"{it.TenMon} ({it.GhiChu})";
                int idx = dgvItems.Rows.Add(false, title, it.SoLuong, it.SoLuong, $"{it.DonGia + it.GiaTopping:N0} đ");
                dgvItems.Rows[idx].Tag = it;
            }
            UpdateSummary();
        }

        private void ValidateRow(int rowIdx)
        {
            var row = dgvItems.Rows[rowIdx];
            if (row.Tag is not OrderItemDto it) return;

            if (!int.TryParse(row.Cells["ColQty"].Value?.ToString(), out int qty) || qty < 1)
                qty = 1;
            if (qty > it.SoLuong)
                qty = it.SoLuong;

            if (row.Cells["ColQty"].Value?.ToString() != qty.ToString())
                row.Cells["ColQty"].Value = qty;
        }

        private List<SplitBillItemRequest> CollectSelectedItems(out int totalQty, out decimal totalMoney)
        {
            dgvItems.EndEdit();
            var list = new List<SplitBillItemRequest>();
            totalQty = 0;
            totalMoney = 0;

            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                bool picked = row.Cells["ColPick"].Value is bool b && b;
                if (!picked || row.Tag is not OrderItemDto it) continue;

                int qty = int.TryParse(row.Cells["ColQty"].Value?.ToString(), out int q) ? q : it.SoLuong;
                qty = Math.Clamp(qty, 1, it.SoLuong);
                list.Add(new SplitBillItemRequest { MaCTHD = it.MaCTHD, SoLuongTach = qty });
                totalQty += qty;
                totalMoney += (it.DonGia + it.GiaTopping) * qty;
            }
            return list;
        }

        private void UpdateSummary()
        {
            CollectSelectedItems(out int qty, out decimal money);
            lblSummary.ForeColor = CafeTheme.CoffeePrimary;
            lblSummary.Text = $"Đã chọn tách: {qty} ly/món  •  Tạm tính: {money:N0} đ";
        }

        private async Task ConfirmSplitAsync()
        {
            if (cboTargetTable.SelectedItem is not TableOverviewDto target)
            {
                lblSummary.Text = "Vui lòng chọn bàn trống đích.";
                lblSummary.ForeColor = CafeTheme.DangerRed;
                return;
            }

            var items = CollectSelectedItems(out int qty, out _);
            if (items.Count == 0 || qty <= 0)
            {
                lblSummary.Text = "Vui lòng tích chọn ít nhất 1 món cần tách.";
                lblSummary.ForeColor = CafeTheme.DangerRed;
                return;
            }

            btnConfirm.Enabled = false;
            btnConfirm.Text = "Đang tách...";
            try
            {
                var res = await ApiService.PostAsync<SplitTableRequest, string>("api/tables/split-table", new SplitTableRequest
                {
                    FromMaBan = _sourceTable.MaBan,
                    ToMaBan = target.MaBan,
                    Items = items
                });

                NotificationService.Push(
                    res.Success ? "Tách bàn thành công" : "Không thể tách bàn",
                    res.Message,
                    res.Success ? NotificationKind.Success : NotificationKind.Warning,
                    "tables");

                if (res.Success)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    lblSummary.Text = res.Message;
                    lblSummary.ForeColor = CafeTheme.DangerRed;
                }
            }
            finally
            {
                if (!btnConfirm.IsDisposed)
                {
                    btnConfirm.Enabled = true;
                    btnConfirm.Text = "XÁC NHẬN TÁCH BÀN";
                }
            }
        }
    }
}
