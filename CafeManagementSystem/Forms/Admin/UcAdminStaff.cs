using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminStaff : UserControl, IAdminRefreshable
    {
        public Task RefreshDataAsync() => LoadStaffAsync();
        private ModernTextBox txtSearch = null!;
        private DataGridView dgvStaff = null!;
        private Label lblFormTitle = null!;
        private ModernTextBox txtHoTen = null!, txtSdt = null!, txtUsername = null!, txtPassword = null!, txtChucVu = null!, txtCaLamViec = null!;
        private ComboBox cboRole = null!;
        private RoundedButton btnToggleLock = null!;

        private List<StaffDto> _staffList = new();
        private StaffDto? _selectedStaff;
        private bool _suppressSelection;

        private sealed record RoleOption(int RoleId, string Label, string DefaultTitle)
        {
            public override string ToString() => Label;
        }
        private static readonly RoleOption[] RoleOptions =
        {
            new(1, "1 - Quản lý (Admin)", "Quản lý"),
            new(2, "2 - Thu ngân (POS)", "Thu ngân"),
            new(3, "3 - Pha chế (KDS)", "Pha chế")
        };

        public UcAdminStaff()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadStaffAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ NHÂN SỰ & PHÂN QUYỀN (RBAC)",
                "UC18 • Quản lý hồ sơ nhân viên, cấp vai trò RoleID (1/2/3), khóa/mở tài khoản (chặn tự khóa/xóa Admin đang đăng nhập)");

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

            // LEFT: Bảng nhân viên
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
                Size = new Size(320, 38),
                Placeholder = "Tìm họ tên, username hoặc SĐT..."
            };
            txtSearch.ValueChanged += async (s, e) => await LoadStaffAsync();

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Location = new Point(332, 3),
                Size = new Size(96, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await LoadStaffAsync();
            filterBar.Controls.AddRange(new Control[] { txtSearch, btnRefresh });

            dgvStaff = AdminUiHelper.CreateFlatGrid();
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNV", HeaderText = "Mã", FillWeight = 9 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "HoTen", HeaderText = "Họ tên", FillWeight = 24 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "Username", HeaderText = "Username", FillWeight = 16 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "SDT", HeaderText = "SĐT", FillWeight = 16 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "ChucVu", HeaderText = "Chức vụ", FillWeight = 15 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "CaLamViec", HeaderText = "Ca làm", FillWeight = 13 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "TrangThai", HeaderText = "Trạng thái", FillWeight = 15 });
            dgvStaff.SelectionChanged += DgvStaff_SelectionChanged;
            dgvStaff.CellFormatting += DgvStaff_CellFormatting;

            var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            gridWrap.Controls.Add(dgvStaff);

            leftCard.Controls.Add(gridWrap);
            leftCard.Controls.Add(filterBar);

            // RIGHT: Form nhân sự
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
                Text = "THÊM NHÂN VIÊN MỚI",
                Font = CafeTheme.FontSubHeading(11f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(18, 16),
                AutoSize = true
            };
            rightCard.Controls.Add(lblFormTitle);

            int fx = 18, fw = 340, fy = 50;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Họ và tên *", fx, fy));
            txtHoTen = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 38), Placeholder = "VD: Nguyễn Văn A" };
            rightCard.Controls.Add(txtHoTen);

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Số điện thoại *", fx, fy));
            txtSdt = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(162, 38), Placeholder = "090xxxxxxx" };

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ca làm việc", fx + 174, fy));
            txtCaLamViec = new ModernTextBox { Location = new Point(fx + 174, fy + 22), Size = new Size(166, 38), Placeholder = "Ca sáng / Full-time" };
            rightCard.Controls.AddRange(new Control[] { txtSdt, txtCaLamViec });

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên đăng nhập (Username) *", fx, fy));
            txtUsername = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 38), Placeholder = "VD: thungan2" };
            rightCard.Controls.Add(txtUsername);

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Mật khẩu (bỏ trống khi sửa nếu không đổi)", fx, fy));
            txtPassword = new ModernTextBox { Location = new Point(fx, fy + 22), Size = new Size(fw, 38), Placeholder = "Nhập mật khẩu >= 4 ký tự", IsPassword = true };
            rightCard.Controls.Add(txtPassword);

            fy += 68;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Phân quyền RoleID *", fx, fy));
            cboRole = AdminUiHelper.CreateStyledComboBox(fx, fy + 24, 185);
            cboRole.Items.AddRange(RoleOptions);
            cboRole.SelectedIndex = 1;
            cboRole.SelectedIndexChanged += (s, e) =>
            {
                if (cboRole.SelectedItem is not RoleOption r) return;
                string current = txtChucVu.Value.Trim();
                // Tự cập nhật chức vụ mặc định khi đang tạo mới hoặc chức vụ hiện tại đang là tên mặc định của vai trò cũ
                if (_selectedStaff == null || string.IsNullOrEmpty(current) || RoleOptions.Any(x => x.DefaultTitle == current))
                    txtChucVu.Value = r.DefaultTitle;
            };

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Chức vụ", fx + 195, fy));
            txtChucVu = new ModernTextBox { Location = new Point(fx + 195, fy + 20), Size = new Size(145, 38), Placeholder = "Thu ngân" };
            txtChucVu.Value = "Thu ngân";
            rightCard.Controls.AddRange(new Control[] { cboRole, txtChucVu });

            fy += 74;
            var btnAdd = new RoundedButton { Text = "Thêm mới", Location = new Point(fx, fy), Size = new Size(108, 38), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAdd.Click += async (s, e) => await SaveStaffAsync(isNew: true);

            var btnSave = new RoundedButton { Text = "Lưu sửa", Location = new Point(fx + 116, fy), Size = new Size(108, 38), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnSave.Click += async (s, e) => await SaveStaffAsync(isNew: false);

            var btnClear = new RoundedButton
            {
                Text = "Làm mới",
                Location = new Point(fx + 232, fy),
                Size = new Size(108, 38),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClear.Click += (s, e) => ClearForm();

            fy += 48;
            btnToggleLock = new RoundedButton
            {
                Text = "Khóa / Mở tài khoản",
                Location = new Point(fx, fy),
                Size = new Size(192, 38),
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(185, 108, 32)
            };
            btnToggleLock.Click += async (s, e) => await ToggleLockAsync();

            var btnDelete = new RoundedButton
            {
                Text = "Xóa nhân viên",
                Location = new Point(fx + 202, fy),
                Size = new Size(138, 38),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48)
            };
            btnDelete.Click += async (s, e) => await DeleteStaffAsync();

            rightCard.Controls.AddRange(new Control[] { btnAdd, btnSave, btnClear, btnToggleLock, btnDelete });

            host.Controls.Add(leftCard, 0, 0);
            host.Controls.Add(rightCard, 1, 0);

            Controls.Add(host);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private async Task LoadStaffAsync()
        {
            string kw = Uri.EscapeDataString(txtSearch.Value.Trim());
            var res = await ApiService.GetAsync<List<StaffDto>>($"api/admin/staff?keyword={kw}");
            if (!res.Success || res.Data == null) return;

            _staffList = res.Data;
            _suppressSelection = true;
            try
            {
                dgvStaff.Rows.Clear();
                foreach (var nv in _staffList)
                {
                    int idx = dgvStaff.Rows.Add(
                        nv.MaNV,
                        nv.HoTen,
                        nv.Username,
                        nv.SDT,
                        $"{nv.ChucVu} (R{nv.RoleID})",
                        nv.CaLamViec ?? "-",
                        nv.TrangThai ? "Hoạt động" : "Đã khóa");

                    if (!nv.TrangThai)
                        dgvStaff.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(248, 240, 240);
                }
            }
            finally { _suppressSelection = false; }
        }

        private void DgvStaff_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelection || dgvStaff.SelectedRows.Count == 0) return;
            int maNV = Convert.ToInt32(dgvStaff.SelectedRows[0].Cells["MaNV"].Value);
            var nv = _staffList.FirstOrDefault(x => x.MaNV == maNV);
            if (nv == null) return;

            _selectedStaff = nv;
            lblFormTitle.Text = $"CHỈNH SỬA NHÂN VIÊN #{nv.MaNV}";
            txtHoTen.Value = nv.HoTen;
            txtSdt.Value = nv.SDT;
            txtUsername.Value = nv.Username;
            txtPassword.ClearValue();
            txtChucVu.Value = nv.ChucVu;
            txtCaLamViec.Value = nv.CaLamViec ?? string.Empty;

            var roleMatch = RoleOptions.FirstOrDefault(r => r.RoleId == nv.RoleID);
            if (roleMatch != null) cboRole.SelectedItem = roleMatch;

            btnToggleLock.Text = nv.TrangThai ? "Khóa tài khoản" : "Mở khóa tài khoản";
            btnToggleLock.NormalColor = nv.TrangThai ? CafeTheme.WarningAmber : CafeTheme.SuccessGreen;
            btnToggleLock.Invalidate();
        }

        private void DgvStaff_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvStaff.Columns[e.ColumnIndex].Name != "TrangThai" || e.Value == null) return;
            bool active = e.Value.ToString() == "Hoạt động";
            e.CellStyle!.ForeColor = active ? CafeTheme.SuccessGreen : CafeTheme.DangerRed;
            e.CellStyle.Font = CafeTheme.FontBodyBold(9.2f);
        }

        private void ClearForm()
        {
            _selectedStaff = null;
            lblFormTitle.Text = "THÊM NHÂN VIÊN MỚI";
            txtHoTen.ClearValue();
            txtSdt.ClearValue();
            txtUsername.ClearValue();
            txtPassword.ClearValue();
            txtCaLamViec.ClearValue();
            cboRole.SelectedIndex = 1;
            txtChucVu.Value = "Thu ngân";
            btnToggleLock.Text = "Khóa / Mở tài khoản";
            btnToggleLock.NormalColor = CafeTheme.WarningAmber;
            btnToggleLock.Invalidate();
            dgvStaff.ClearSelection();
        }

        private async Task SaveStaffAsync(bool isNew)
        {
            if (!isNew && _selectedStaff == null)
            {
                MessageBox.Show("Vui lòng chọn nhân viên cần sửa.", "Chưa chọn nhân viên", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (cboRole.SelectedItem is not RoleOption roleOpt) return;

            var req = new UpsertStaffRequest
            {
                HoTen = txtHoTen.Value.Trim(),
                SDT = txtSdt.Value.Trim(),
                Username = txtUsername.Value.Trim(),
                Password = string.IsNullOrWhiteSpace(txtPassword.Value) ? null : txtPassword.Value,
                RoleID = roleOpt.RoleId,
                ChucVu = string.IsNullOrWhiteSpace(txtChucVu.Value) ? roleOpt.DefaultTitle : txtChucVu.Value.Trim(),
                CaLamViec = string.IsNullOrWhiteSpace(txtCaLamViec.Value) ? null : txtCaLamViec.Value.Trim(),
                TrangThai = _selectedStaff?.TrangThai ?? true
            };

            int adminId = AppSession.CurrentUser?.UserId ?? 0;
            var res = isNew
                ? await ApiService.PostAsync<UpsertStaffRequest, StaffDto>("api/admin/staff", req)
                : await ApiService.PutAsync<UpsertStaffRequest, StaffDto>($"api/admin/staff/{_selectedStaff!.MaNV}?currentAdminId={adminId}", req);

            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Thao tác thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearForm();
            await LoadStaffAsync();
        }

        private async Task ToggleLockAsync()
        {
            if (_selectedStaff == null)
            {
                MessageBox.Show("Vui lòng chọn nhân viên cần khóa/mở khóa.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int adminId = AppSession.CurrentUser?.UserId ?? 0;
            if (_selectedStaff.MaNV == adminId && _selectedStaff.TrangThai)
            {
                MessageBox.Show("Không thể tự khóa tài khoản Quản lý đang đăng nhập!", "Hành động bị chặn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var req = new ToggleStaffStatusRequest
            {
                TrangThai = !_selectedStaff.TrangThai,
                CurrentAdminId = adminId
            };

            var res = await ApiService.PostAsync<ToggleStaffStatusRequest, StaffDto>($"api/admin/staff/{_selectedStaff.MaNV}/toggle-status", req);
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Không thể thực hiện", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearForm();
            await LoadStaffAsync();
        }

        private async Task DeleteStaffAsync()
        {
            if (_selectedStaff == null)
            {
                MessageBox.Show("Vui lòng chọn nhân viên cần xóa.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int adminId = AppSession.CurrentUser?.UserId ?? 0;
            if (_selectedStaff.MaNV == adminId)
            {
                MessageBox.Show("Không thể tự xóa tài khoản Quản lý đang đăng nhập!", "Hành động bị chặn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show($"Xóa nhân viên '{_selectedStaff.HoTen}'?", "Xác nhận xóa", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var res = await ApiService.DeleteAsync<bool>($"api/admin/staff/{_selectedStaff.MaNV}?currentAdminId={adminId}");
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Không thể xóa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ClearForm();
            await LoadStaffAsync();
        }
    }
}

