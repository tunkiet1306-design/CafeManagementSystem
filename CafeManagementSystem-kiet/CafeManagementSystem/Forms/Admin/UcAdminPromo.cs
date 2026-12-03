using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Globalization;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminPromo : UserControl, IAdminRefreshable
    {
        public Task RefreshDataAsync() => LoadPromosAsync();
        private ModernTextBox txtSearch = null!;
        private DataGridView dgvPromos = null!;
        private Label lblFormTitle = null!;
        private ModernTextBox txtCode = null!, txtName = null!, txtPercent = null!, txtMinOrder = null!, txtQtyLeft = null!;
        private DateTimePicker dtpStart = null!, dtpEnd = null!;

        private List<PromoDto> _promos = new();
        private string? _editingCode;
        private bool _suppressSelection;

        public UcAdminPromo()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadPromosAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ CHƯƠNG TRÌNH KHUYẾN MÃI & VOUCHER",
                "UC19 • Tạo, chỉnh sửa & theo dõi số lượt còn lại và thời hạn hiệu lực mã khuyến mãi (KHUYENMAI)");

            var host = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                ColumnCount = 2,
                RowCount = 1,
                BackColor = CafeTheme.CreamBg
            };
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 63f));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37f));

            // LEFT: Danh sách Voucher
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
                Location = new Point(0, 3),
                Size = new Size(310, 38),
                Placeholder = "Tìm mã hoặc tên khuyến mãi..."
            };
            txtSearch.ValueChanged += async (s, e) => await LoadPromosAsync();

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Location = new Point(322, 3),
                Size = new Size(96, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await LoadPromosAsync();
            filterBar.Controls.AddRange(new Control[] { txtSearch, btnRefresh });

            dgvPromos = AdminUiHelper.CreateFlatGrid();
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaKM", HeaderText = "Mã Voucher", FillWeight = 16 });
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenKM", HeaderText = "Tên chương trình", FillWeight = 28 });
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "PhanTram", HeaderText = "Giảm", FillWeight = 10 });
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "DonToiThieu", HeaderText = "Đơn tối thiểu", FillWeight = 16 });
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoLuongConLai", HeaderText = "Còn lại", FillWeight = 10 });
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "ThoiHan", HeaderText = "Thời hạn", FillWeight = 22 });
            dgvPromos.Columns.Add(new DataGridViewTextBoxColumn { Name = "TinhTrang", HeaderText = "Tình trạng", FillWeight = 14 });
            dgvPromos.SelectionChanged += DgvPromos_SelectionChanged;
            dgvPromos.CellFormatting += DgvPromos_CellFormatting;

            var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            gridWrap.Controls.Add(dgvPromos);

            leftCard.Controls.Add(gridWrap);
            leftCard.Controls.Add(filterBar);

            // RIGHT: Form Voucher
            var rightCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            lblFormTitle = new Label
            {
                Text = "TẠO MÃ KHUYẾN MÃI MỚI",
                Font = CafeTheme.FontSubHeading(11f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(18, 16),
                AutoSize = true
            };
            rightCard.Controls.Add(lblFormTitle);

            int fx = 18, fw = 340, fy = 52;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Mã Voucher (tối đa 20 ký tự) *", fx, fy));
            txtCode = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 38), Placeholder = "VD: SUMMER15" };
            rightCard.Controls.Add(txtCode);

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên chương trình *", fx, fy));
            txtName = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 38), Placeholder = "VD: Giảm 15% mùa hè" };
            rightCard.Controls.Add(txtName);

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("% Giảm (1 - 100) *", fx, fy));
            txtPercent = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(162, 38), Placeholder = "10" };

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Số lượt còn lại *", fx + 174, fy));
            txtQtyLeft = new ModernTextBox { Location = new Point(fx + 174, fy + 22), Size = new Size(166, 38), Placeholder = "50" };
            rightCard.Controls.AddRange(new Control[] { txtPercent, txtQtyLeft });

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Đơn hàng tối thiểu (VNĐ)", fx, fy));
            txtMinOrder = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 38), Placeholder = "VD: 50000" };
            rightCard.Controls.Add(txtMinOrder);

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ngày bắt đầu", fx, fy));
            dtpStart = new DateTimePicker
            {
                Location = new Point(fx, fy + 24),
                Width = 162,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Font = CafeTheme.FontBody(10f)
            };

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ngày kết thúc", fx + 174, fy));
            dtpEnd = new DateTimePicker
            {
                Location = new Point(fx + 174, fy + 24),
                Width = 166,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = DateTime.Today.AddMonths(1),
                Font = CafeTheme.FontBody(10f)
            };
            rightCard.Controls.AddRange(new Control[] { dtpStart, dtpEnd });

            fy += 74;
            var btnAdd = new RoundedButton { Text = "Tạo Voucher", Location = new Point(fx, fy), Size = new Size(108, 38), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAdd.Click += async (s, e) => await SavePromoAsync(isNew: true);

            var btnSave = new RoundedButton { Text = "Lưu sửa", Location = new Point(fx + 116, fy), Size = new Size(108, 38), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnSave.Click += async (s, e) => await SavePromoAsync(isNew: false);

            var btnDelete = new RoundedButton { Text = "Xóa", Location = new Point(fx + 232, fy), Size = new Size(108, 38), NormalColor = CafeTheme.DangerRed, HoverColor = Color.FromArgb(175, 48, 48) };
            btnDelete.Click += async (s, e) => await DeletePromoAsync();

            var btnClear = new RoundedButton
            {
                Text = "Làm mới form",
                Location = new Point(fx, fy + 48),
                Size = new Size(fw, 34),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClear.Click += (s, e) => ClearForm();

            rightCard.Controls.AddRange(new Control[] { btnAdd, btnSave, btnDelete, btnClear });

            host.Controls.Add(leftCard, 0, 0);
            host.Controls.Add(rightCard, 1, 0);

            Controls.Add(host);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private async Task LoadPromosAsync()
        {
            string kw = Uri.EscapeDataString(txtSearch.Value.Trim());
            var res = await ApiService.GetAsync<List<PromoDto>>($"api/admin/promos?keyword={kw}");
            if (!res.Success || res.Data == null) return;

            _promos = res.Data;
            _suppressSelection = true;
            try
            {
                dgvPromos.Rows.Clear();
                var now = DateTime.Now;
                foreach (var p in _promos)
                {
                    string state = now < p.NgayBatDau
                        ? "Chưa bắt đầu"
                        : now > p.NgayKetThuc
                            ? "Hết hạn"
                            : p.SoLuongConLai <= 0
                                ? "Hết lượt"
                                : "Đang chạy";

                    dgvPromos.Rows.Add(
                        p.MaKM,
                        p.TenKM,
                        $"{p.PhanTramGiam}%",
                        $"{p.DonToiThieu:N0} đ",
                        p.SoLuongConLai,
                        $"{p.NgayBatDau:dd/MM/yy} - {p.NgayKetThuc:dd/MM/yy}",
                        state);
                }
            }
            finally { _suppressSelection = false; }
        }

        private void DgvPromos_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelection || dgvPromos.SelectedRows.Count == 0) return;
            string code = dgvPromos.SelectedRows[0].Cells["MaKM"].Value?.ToString() ?? string.Empty;
            var p = _promos.FirstOrDefault(x => x.MaKM == code);
            if (p == null) return;

            _editingCode = p.MaKM;
            lblFormTitle.Text = $"CHỈNH SỬA VOUCHER: {p.MaKM}";
            txtCode.Value = p.MaKM;
            txtCode.Enabled = false;
            txtCode.FillColor = Color.FromArgb(238, 234, 228);
            txtCode.Invalidate();
            txtName.Value = p.TenKM;
            txtPercent.Value = p.PhanTramGiam.ToString();
            txtMinOrder.Value = p.DonToiThieu.ToString("0.##", CultureInfo.InvariantCulture);
            txtQtyLeft.Value = p.SoLuongConLai.ToString();
            dtpStart.Value = p.NgayBatDau.Date;
            dtpEnd.Value = p.NgayKetThuc.Date;
        }

        private void DgvPromos_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvPromos.Columns[e.ColumnIndex].Name != "TinhTrang" || e.Value == null) return;
            string s = e.Value.ToString() ?? string.Empty;
            e.CellStyle!.ForeColor = s switch
            {
                "Đang chạy" => CafeTheme.SuccessGreen,
                "Chưa bắt đầu" => CafeTheme.InfoBlue,
                _ => CafeTheme.DangerRed
            };
            e.CellStyle.Font = CafeTheme.FontBodyBold(9.2f);
        }

        private void ClearForm()
        {
            _editingCode = null;
            lblFormTitle.Text = "TẠO MÃ KHUYẾN MÃI MỚI";
            txtCode.Enabled = true;
            txtCode.FillColor = CafeTheme.SoftInputBg;
            txtCode.Invalidate();
            txtCode.ClearValue();
            txtName.ClearValue();
            txtPercent.ClearValue();
            txtMinOrder.ClearValue();
            txtQtyLeft.ClearValue();
            dtpStart.Value = DateTime.Today;
            dtpEnd.Value = DateTime.Today.AddMonths(1);
            dgvPromos.ClearSelection();
        }

        private async Task SavePromoAsync(bool isNew)
        {
            if (!isNew && string.IsNullOrEmpty(_editingCode))
            {
                MessageBox.Show("Vui lòng chọn một mã khuyến mãi trong bảng để cập nhật.", "Chưa chọn Voucher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!int.TryParse(txtPercent.Value.Trim(), out int pct) || pct < 1 || pct > 100)
            {
                MessageBox.Show("Phần trăm giảm phải là số nguyên từ 1 đến 100.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!int.TryParse(txtQtyLeft.Value.Trim(), out int qty) || qty < 0)
            {
                MessageBox.Show("Số lượt còn lại phải là số nguyên >= 0.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string minRaw = string.IsNullOrWhiteSpace(txtMinOrder.Value) ? "0" : txtMinOrder.Value.Trim().Replace(",", "");
            if (!decimal.TryParse(minRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal minOrder) || minOrder < 0)
            {
                MessageBox.Show("Đơn tối thiểu không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new UpsertPromoRequest
            {
                MaKM = (isNew ? txtCode.Value : _editingCode!).Trim().ToUpperInvariant(),
                TenKM = txtName.Value.Trim(),
                PhanTramGiam = pct,
                DonToiThieu = minOrder,
                SoLuongConLai = qty,
                NgayBatDau = dtpStart.Value.Date,
                NgayKetThuc = dtpEnd.Value.Date
            };

            var res = isNew
                ? await ApiService.PostAsync<UpsertPromoRequest, PromoDto>("api/admin/promos", req)
                : await ApiService.PutAsync<UpsertPromoRequest, PromoDto>($"api/admin/promos/{Uri.EscapeDataString(_editingCode!)}", req);

            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Thao tác thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearForm();
            await LoadPromosAsync();
        }

        private async Task DeletePromoAsync()
        {
            if (string.IsNullOrEmpty(_editingCode))
            {
                MessageBox.Show("Vui lòng chọn mã khuyến mãi cần xóa.", "Chưa chọn Voucher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show($"Xóa mã khuyến mãi '{_editingCode}'?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var res = await ApiService.DeleteAsync<bool>($"api/admin/promos/{Uri.EscapeDataString(_editingCode)}");
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Không thể xóa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearForm();
            await LoadPromosAsync();
        }
    }
}

