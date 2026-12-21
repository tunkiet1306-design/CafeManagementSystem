using CafeManagementSystem.Forms.Staff;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminStaff : UserControl
    {
        private RoundedButton btnTabProfiles = null!, btnTabAttendance = null!;
        private Panel pnlProfilesHost = null!, pnlAttendanceHost = null!;

        // Tab 1: Hồ sơ & Phân quyền
        private ModernTextBox txtSearch = null!;
        private PillBadge badgePresenceSummary = null!;
        private DataGridView dgvStaff = null!;
        private Label lblFormTitle = null!;
        private ModernTextBox txtHoTen = null!, txtSdt = null!, txtUsername = null!, txtPassword = null!, txtChucVu = null!, txtLuongTheoCa = null!;
        private ComboBox cboRole = null!, cboCaLamViec = null!;
        private RoundedButton btnToggleLock = null!;
        private PictureBox picStaffFace = null!;
        private PillBadge badgeStaffFace = null!;
        private Label lblStaffFaceInfo = null!;
        private RoundedButton btnEnrollFace = null!, btnResetFace = null!;

        // Tab 2: Chấm công & Khuôn mặt
        private DateTimePicker dtpAttFrom = null!, dtpAttTo = null!;
        private ComboBox cboAttStaff = null!;
        private DataGridView dgvAttendance = null!;
        private Label lblAttTitle = null!, lblAttMeta = null!, lblCheckInCaption = null!, lblCheckOutCaption = null!;
        private PillBadge badgeAttFaceVerify = null!;
        private PictureBox picCheckIn = null!, picCheckOut = null!;
        private ModernTextBox txtBonus = null!, txtBonusNote = null!;
        private RoundedButton btnSaveBonus = null!, btnForceCheckOut = null!, btnDeleteShift = null!;

        private List<StaffDto> _staffList = new();
        private StaffDto? _selectedStaff;
        private bool _suppressSelection;
        private Bitmap? _staffFaceBmp;

        private List<ShiftAttendanceDto> _attendanceList = new();
        private ShiftAttendanceDto? _selectedAttendance;
        private bool _suppressAttSelection;
        private Bitmap? _checkInPhotoBmp;
        private Bitmap? _checkOutPhotoBmp;
        private DateTime _lastKnownToday = DateTime.Today;
        private readonly ToolTip _attToolTip = new();

        private sealed record RoleOption(int RoleId, string Label, string DefaultTitle, decimal DefaultShiftSalary)
        {
            public override string ToString() => Label;
        }

        private sealed record StaffFilterOption(int? MaNV, string Label)
        {
            public override string ToString() => Label;
        }

        private static readonly RoleOption[] RoleOptions =
        {
            new(1, "Quản lý cửa hàng", "Quản lý", 45000m),
            new(2, "Thu ngân quầy", "Thu ngân", 25000m),
            new(3, "Nhân viên pha chế", "Pha chế", 28000m)
        };

        public UcAdminStaff()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await RefreshAllAsync();
            Disposed += (s, e) =>
            {
                if (picStaffFace != null && !picStaffFace.IsDisposed) picStaffFace.Image = null;
                if (picCheckIn != null && !picCheckIn.IsDisposed) picCheckIn.Image = null;
                if (picCheckOut != null && !picCheckOut.IsDisposed) picCheckOut.Image = null;
                _staffFaceBmp?.Dispose();
                _staffFaceBmp = null;
                _checkInPhotoBmp?.Dispose();
                _checkInPhotoBmp = null;
                _checkOutPhotoBmp?.Dispose();
                _checkOutPhotoBmp = null;
                _attToolTip.Dispose();
            };
        }

        public async Task RefreshAllAsync()
        {
            SyncAttendanceDateIfMidnightCrossed();
            await LoadStaffAsync();
            if (pnlAttendanceHost.Visible)
                await LoadAttendanceAsync();
        }

        /// <summary>
        /// Nhận sự kiện SignalR thời gian thực khi nhân viên đăng nhập, đăng xuất, vô ca hoặc tan ca.
        /// </summary>
        public void ApplyLiveStaffStatus(StaffStatusChangedEvent evt)
        {
            if (IsDisposed || !IsHandleCreated) return;

            var match = _staffList.FirstOrDefault(x => x.MaNV == evt.MaNV);
            if (match != null)
            {
                if (evt.RoleID.HasValue)
                    match.RoleID = evt.RoleID.Value;
                if (!string.IsNullOrWhiteSpace(evt.ChucVu))
                    match.ChucVu = evt.ChucVu;
                match.TrangThai = evt.TrangThai;
                match.IsOnline = evt.IsOnline;
                match.IsInShift = evt.IsInShift;
                match.ActivityStatusText = evt.ActivityStatusText;
                if (evt.HasRegisteredFace.HasValue)
                    match.HasRegisteredFace = evt.HasRegisteredFace.Value;
                if (evt.RegisteredFaceCount.HasValue)
                    match.RegisteredFaceCount = evt.RegisteredFaceCount.Value;
                BindStaffGrid(preserveSelectionId: _selectedStaff?.MaNV);
                if (_selectedStaff?.MaNV == evt.MaNV && (evt.HasRegisteredFace.HasValue || evt.RegisteredFaceCount.HasValue))
                    _ = LoadSelectedStaffFaceAsync(match);
            }
            else
            {
                _ = LoadStaffAsync();
            }

            if (pnlAttendanceHost.Visible && !string.IsNullOrWhiteSpace(evt.EventMessage))
                _ = LoadAttendanceAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "QUẢN LÝ NHÂN SỰ, PHÂN QUYỀN & CHẤM CÔNG",
                "Theo dõi trạng thái hoạt động trực tuyến, phân quyền, lương theo ca và ảnh nhận diện khuôn mặt");

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 450,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 16, 18, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            btnTabAttendance = AdminUiHelper.CreateTabButton("2. Chấm công & Khuôn mặt", false);
            btnTabAttendance.Size = new Size(206, 36);
            btnTabAttendance.Margin = new Padding(10, 0, 0, 0);
            btnTabAttendance.Click += async (s, e) =>
            {
                SyncAttendanceDateIfMidnightCrossed();
                SwitchTab(showProfiles: false);
                await LoadAttendanceAsync();
            };

            btnTabProfiles = AdminUiHelper.CreateTabButton("1. Hồ sơ & Phân quyền", true);
            btnTabProfiles.Size = new Size(198, 36);
            btnTabProfiles.Margin = new Padding(0);
            btnTabProfiles.Click += async (s, e) =>
            {
                SwitchTab(showProfiles: true);
                await LoadStaffAsync();
            };

            hdrRight.Controls.Add(btnTabAttendance);
            hdrRight.Controls.Add(btnTabProfiles);
            header.Controls.Add(hdrRight);

            BuildProfilesView();
            BuildAttendanceView();

            var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };
            contentHost.Controls.Add(pnlProfilesHost);
            contentHost.Controls.Add(pnlAttendanceHost);

            Controls.Add(contentHost);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void BuildProfilesView()
        {
            pnlProfilesHost = new Panel { Dock = DockStyle.Fill, BackColor = CafeTheme.CreamBg };

            var host = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                ColumnCount = 2,
                RowCount = 1,
                BackColor = CafeTheme.CreamBg
            };
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60f));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));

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
                Size = new Size(276, 38),
                Placeholder = "Tìm họ tên, username hoặc SĐT..."
            };
            AdminUiHelper.AttachSearchDebounce(this, txtSearch, LoadStaffAsync, 300);

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Location = new Point(286, 3),
                Size = new Size(92, 38),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await LoadStaffAsync();

            badgePresenceSummary = new PillBadge
            {
                Text = "Đang hoạt động: 0",
                Dock = DockStyle.Right,
                Width = 178,
                Font = CafeTheme.FontSmall(8.4f)
            };
            badgePresenceSummary.ApplyTone(CafeTheme.SemanticTone.Success);
            var badgeWrap = new Panel { Dock = DockStyle.Right, Width = 186, Padding = new Padding(6, 9, 0, 9), BackColor = Color.Transparent };
            badgeWrap.Controls.Add(badgePresenceSummary);

            filterBar.Controls.AddRange(new Control[] { txtSearch, btnRefresh, badgeWrap });

            dgvStaff = AdminUiHelper.CreateFlatGrid();
            dgvStaff.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            dgvStaff.ColumnHeadersDefaultCellStyle.Font = CafeTheme.FontBodyBold(8.8f);
            dgvStaff.DefaultCellStyle.Padding = new Padding(4, 3, 4, 3);
            dgvStaff.DefaultCellStyle.Font = CafeTheme.FontBody(8.8f);
            dgvStaff.AlternatingRowsDefaultCellStyle.Padding = new Padding(4, 3, 4, 3);
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNV", HeaderText = "Mã", FillWeight = 7 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "HoTen", HeaderText = "Họ tên", FillWeight = 19 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "Username", HeaderText = "Tài khoản", FillWeight = 13 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "SDT", HeaderText = "SĐT", FillWeight = 12 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "ChucVu", HeaderText = "Chức vụ", FillWeight = 12 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "CaLamViec", HeaderText = "Ca làm", FillWeight = 11 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "LuongTheoCa", HeaderText = "Lương/giờ", FillWeight = 12 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "KhuonMat", HeaderText = "Định danh", FillWeight = 12 });
            dgvStaff.Columns.Add(new DataGridViewTextBoxColumn { Name = "TrangThai", HeaderText = "Trạng thái", FillWeight = 16 });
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
                Padding = new Padding(16),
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
                Location = new Point(16, 14),
                AutoSize = true
            };
            rightCard.Controls.Add(lblFormTitle);

            int fx = 16, fw = 340, fy = 42;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Họ và tên *", fx, fy));
            txtHoTen = new ModernTextBox { Location = new Point(fx, fy + 20), Size = new Size(fw, 36), Placeholder = "VD: Nguyễn Văn A" };
            rightCard.Controls.Add(txtHoTen);

            fy += 60;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Số điện thoại *", fx, fy));
            txtSdt = new ModernTextBox { Location = new Point(fx, fy + 20), Size = new Size(162, 36), Placeholder = "090xxxxxxx" };

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Ca làm mặc định", fx + 174, fy));
            cboCaLamViec = AdminUiHelper.CreateStyledComboBox(fx + 174, fy + 23, 166);
            ResetShiftComboItems();
            rightCard.Controls.AddRange(new Control[] { txtSdt, cboCaLamViec });

            fy += 60;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Tên đăng nhập (Username) *", fx, fy));
            txtUsername = new ModernTextBox { Location = new Point(fx, fy + 20), Size = new Size(fw, 36), Placeholder = "VD: thungan2" };
            rightCard.Controls.Add(txtUsername);

            fy += 60;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Mật khẩu (bỏ trống khi sửa nếu không đổi)", fx, fy));
            txtPassword = new ModernTextBox { Location = new Point(fx, fy + 20), Size = new Size(fw, 36), Placeholder = "Nhập mật khẩu >= 4 ký tự", IsPassword = true };
            rightCard.Controls.Add(txtPassword);

            fy += 60;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Vai trò hệ thống *", fx, fy));
            cboRole = AdminUiHelper.CreateStyledComboBox(fx, fy + 22, 185);
            cboRole.Items.AddRange(RoleOptions);
            cboRole.SelectedIndex = 1;
            cboRole.SelectedIndexChanged += (s, e) =>
            {
                if (_selectedStaff == null && cboRole.SelectedItem is RoleOption r)
                {
                    txtChucVu.Value = r.DefaultTitle;
                    txtLuongTheoCa.Value = r.DefaultShiftSalary.ToString("0");
                }
            };

            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Chức vụ", fx + 195, fy));
            txtChucVu = new ModernTextBox { Location = new Point(fx + 195, fy + 19), Size = new Size(145, 36), Placeholder = "Thu ngân" };
            txtChucVu.Value = "Thu ngân";
            rightCard.Controls.AddRange(new Control[] { cboRole, txtChucVu });

            fy += 60;
            rightCard.Controls.Add(AdminUiHelper.CreateFieldLabel("Lương theo giờ (VNĐ / giờ) *", fx, fy));
            txtLuongTheoCa = new ModernTextBox { Location = new Point(fx, fy + 20), Size = new Size(fw, 36), Placeholder = "VD: 25000" };
            txtLuongTheoCa.Value = "25000";
            rightCard.Controls.Add(txtLuongTheoCa);

            fy += 62;
            var btnAdd = new RoundedButton { Text = "Thêm mới", Location = new Point(fx, fy), Size = new Size(108, 36), NormalColor = CafeTheme.SuccessGreen, HoverColor = CafeTheme.SuccessHover };
            btnAdd.Click += async (s, e) => await SaveStaffAsync(isNew: true);

            var btnSave = new RoundedButton { Text = "Lưu sửa", Location = new Point(fx + 116, fy), Size = new Size(108, 36), NormalColor = CafeTheme.CoffeePrimary, HoverColor = CafeTheme.CoffeeHover };
            btnSave.Click += async (s, e) => await SaveStaffAsync(isNew: false);

            var btnClear = new RoundedButton
            {
                Text = "Làm mới",
                Location = new Point(fx + 232, fy),
                Size = new Size(108, 36),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = Color.FromArgb(236, 228, 218),
                ForeColor = CafeTheme.TextPrimary,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };
            btnClear.Click += (s, e) => ClearForm();

            fy += 42;
            btnToggleLock = new RoundedButton
            {
                Text = "Khóa / Mở tài khoản",
                Location = new Point(fx, fy),
                Size = new Size(192, 36),
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(185, 108, 32)
            };
            btnToggleLock.Click += async (s, e) => await ToggleLockAsync();

            var btnDelete = new RoundedButton
            {
                Text = "Xóa nhân viên",
                Location = new Point(fx + 202, fy),
                Size = new Size(138, 36),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48)
            };
            btnDelete.Click += async (s, e) => await DeleteStaffAsync();

            fy += 46;
            // Thẻ quản lý định danh khuôn mặt duy nhất (1 tài khoản = 1 khuôn mặt)
            var pnlFaceCard = new RoundedPanel
            {
                Location = new Point(fx, fy),
                Size = new Size(fw, 140),
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal
            };

            pnlFaceCard.Controls.Add(new Label
            {
                Text = "ĐỊNH DANH KHUÔN MẶT (1 TK = 1 MẶT)",
                Font = CafeTheme.FontBodyBold(8.3f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(10, 9),
                AutoSize = true
            });

            badgeStaffFace = new PillBadge
            {
                Text = "Chưa chọn NV",
                Location = new Point(fw - 110, 6),
                Size = new Size(100, 22),
                Font = CafeTheme.FontSmall(7.6f)
            };
            badgeStaffFace.ApplyTone(CafeTheme.SemanticTone.Neutral);
            pnlFaceCard.Controls.Add(badgeStaffFace);

            picStaffFace = new PictureBox
            {
                Location = new Point(10, 36),
                Size = new Size(84, 92),
                BackColor = CafeTheme.SoftInputBg,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            pnlFaceCard.Controls.Add(picStaffFace);

            lblStaffFaceInfo = new Label
            {
                Text = "Chọn một nhân viên trong bảng để xem, đăng ký hoặc đặt lại khuôn mặt danh tính duy nhất.",
                Font = CafeTheme.FontSmall(8.0f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(102, 36),
                Size = new Size(fw - 112, 50),
                UseMnemonic = false
            };
            pnlFaceCard.Controls.Add(lblStaffFaceInfo);

            btnEnrollFace = new RoundedButton
            {
                Text = "Quét / Thêm ảnh",
                Location = new Point(102, 92),
                Size = new Size(138, 34),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(8.4f),
                Enabled = false
            };
            btnEnrollFace.Click += async (s, e) => await EnrollSelectedStaffFaceAsync();
            pnlFaceCard.Controls.Add(btnEnrollFace);

            btnResetFace = new RoundedButton
            {
                Text = "Xóa mặt",
                Location = new Point(246, 92),
                Size = new Size(84, 34),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Font = CafeTheme.FontBodyBold(8.4f),
                Enabled = false
            };
            btnResetFace.Click += async (s, e) => await ResetSelectedStaffFaceAsync();
            pnlFaceCard.Controls.Add(btnResetFace);

            fy += 148;
            var lblHint = new Label
            {
                Text = "• Nhân viên bắt buộc phải được đăng ký khuôn mặt (1–5 ảnh nhiều góc của cùng 1 người) trước khi đăng nhập hệ thống và tự động vào ca.",
                Font = CafeTheme.FontSmall(8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(fx, fy),
                Size = new Size(fw, 46)
            };

            rightCard.Controls.AddRange(new Control[] { btnAdd, btnSave, btnClear, btnToggleLock, btnDelete, pnlFaceCard, lblHint });

            host.Controls.Add(leftCard, 0, 0);
            host.Controls.Add(rightCard, 1, 0);
            pnlProfilesHost.Controls.Add(host);
        }

        private void BuildAttendanceView()
        {
            pnlAttendanceHost = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 12, 18, 18),
                BackColor = CafeTheme.CreamBg,
                Visible = false
            };

            // Filter bar
            var filterCard = new RoundedPanel
            {
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(12, 10, 12, 10),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            var flpAttFilter = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, WrapContents = false };

            dtpAttFrom = new DateTimePicker
            {
                Width = 118,
                Margin = new Padding(4, 6, 8, 0),
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1),
                Font = CafeTheme.FontBody(9.4f)
            };
            dtpAttTo = new DateTimePicker
            {
                Width = 118,
                Margin = new Padding(4, 6, 12, 0),
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = DateTime.Today,
                Font = CafeTheme.FontBody(9.4f)
            };
            cboAttStaff = new ComboBox
            {
                Width = 200,
                Margin = new Padding(4, 6, 10, 0),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = CafeTheme.FontBody(9.4f)
            };

            var btnFilterAtt = new RoundedButton
            {
                Text = "Lọc chấm công",
                Size = new Size(124, 34),
                Margin = new Padding(4, 2, 0, 0),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnFilterAtt.Click += async (s, e) => await LoadAttendanceAsync();

            flpAttFilter.Controls.AddRange(new Control[]
            {
                new Label { Text = "Từ ngày:", AutoSize = true, Margin = new Padding(0, 9, 2, 0), Font = CafeTheme.FontBodyBold(9f), ForeColor = CafeTheme.TextSecondary },
                dtpAttFrom,
                new Label { Text = "Đến ngày:", AutoSize = true, Margin = new Padding(2, 9, 2, 0), Font = CafeTheme.FontBodyBold(9f), ForeColor = CafeTheme.TextSecondary },
                dtpAttTo,
                new Label { Text = "Nhân viên:", AutoSize = true, Margin = new Padding(2, 9, 2, 0), Font = CafeTheme.FontBodyBold(9f), ForeColor = CafeTheme.TextSecondary },
                cboAttStaff,
                btnFilterAtt
            });
            filterCard.Controls.Add(flpAttFilter);

            var mainGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 12, 0, 0),
                ColumnCount = 2,
                RowCount = 1,
                BackColor = CafeTheme.CreamBg
            };
            mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));

            // Left: Lịch sử chấm công
            var leftCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            leftCard.Controls.Add(new Label
            {
                Text = "LỊCH SỬ XÁC NHẬN VÔ CA / TAN CA (THAM KHẢO ĐI SỚM - TRỄ)",
                Dock = DockStyle.Top,
                Height = 28,
                Font = CafeTheme.FontSubHeading(10f),
                ForeColor = CafeTheme.EspressoDark
            });

            dgvAttendance = AdminUiHelper.CreateFlatGrid();
            dgvAttendance.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            dgvAttendance.ColumnHeadersDefaultCellStyle.Font = CafeTheme.FontBodyBold(8.8f);
            dgvAttendance.DefaultCellStyle.Padding = new Padding(4, 3, 4, 3);
            dgvAttendance.DefaultCellStyle.Font = CafeTheme.FontBody(8.8f);
            dgvAttendance.AlternatingRowsDefaultCellStyle.Padding = new Padding(4, 3, 4, 3);
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaChamCong", HeaderText = "Mã", FillWeight = 6 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "NgayLam", HeaderText = "Ngày", FillWeight = 12 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "HoTen", HeaderText = "Nhân viên", FillWeight = 16 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenCa", HeaderText = "Ca", FillWeight = 10 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "CheckIn", HeaderText = "Vô ca", FillWeight = 17 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "CheckOut", HeaderText = "Tan ca", FillWeight = 14 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "ThoiLuong", HeaderText = "Giờ làm", FillWeight = 9 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "LuongCa", HeaderText = "Lương giờ", FillWeight = 10 });
            dgvAttendance.Columns.Add(new DataGridViewTextBoxColumn { Name = "TienThuong", HeaderText = "Thưởng", FillWeight = 9 });
            dgvAttendance.SelectionChanged += DgvAttendance_SelectionChanged;
            dgvAttendance.CellFormatting += DgvAttendance_CellFormatting;

            var attWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0), BackColor = Color.Transparent };
            attWrap.Controls.Add(dgvAttendance);
            leftCard.Controls.Add(attWrap);
            attWrap.BringToFront();

            // Right: Photo inspector & Bonus editor (compact & dynamically fitted to eliminate horizontal scroll and keep action buttons visible)
            var rightCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 12, 14, 12),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                AutoScroll = true
            };

            lblAttTitle = new Label
            {
                Text = "CHỌN MỘT CA LÀM ĐỂ XEM ẢNH KHUÔN MẶT",
                Font = CafeTheme.FontSubHeading(10f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(14, 10),
                Size = new Size(364, 22),
                AutoEllipsis = true,
                UseMnemonic = false
            };
            lblAttMeta = new Label
            {
                Text = "Ảnh khuôn mặt check-in/out đã được xác thực danh tính AI (1 tài khoản = 1 khuôn mặt duy nhất) kèm giờ thực làm và thưởng chuyên cần.",
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(14, 34),
                Size = new Size(364, 34),
                AutoEllipsis = true,
                UseMnemonic = false
            };

            badgeAttFaceVerify = new PillBadge
            {
                Text = "● Chưa chọn lượt chấm công",
                Location = new Point(14, 72),
                Size = new Size(364, 26),
                Font = CafeTheme.FontBodyBold(8.2f)
            };
            badgeAttFaceVerify.ApplyTone(CafeTheme.SemanticTone.Neutral);

            // 2 khung ảnh khuôn mặt cạnh nhau
            var photoGrid = new TableLayoutPanel
            {
                Location = new Point(14, 104),
                Size = new Size(364, 172),
                ColumnCount = 2,
                RowCount = 2,
                BackColor = Color.Transparent
            };
            photoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            photoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            photoGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            photoGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblCheckInCaption = new Label
            {
                Text = "Ảnh Check-in (Vô ca)",
                Dock = DockStyle.Fill,
                Font = CafeTheme.FontBodyBold(8.2f),
                ForeColor = CafeTheme.EspressoDark,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            lblCheckOutCaption = new Label
            {
                Text = "Ảnh Check-out (Tan ca)",
                Dock = DockStyle.Fill,
                Font = CafeTheme.FontBodyBold(8.2f),
                ForeColor = CafeTheme.EspressoDark,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            picCheckIn = new PictureBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 5, 2), BackColor = CafeTheme.SoftInputBg, BorderStyle = BorderStyle.FixedSingle, SizeMode = PictureBoxSizeMode.Zoom };
            picCheckOut = new PictureBox { Dock = DockStyle.Fill, Margin = new Padding(5, 2, 0, 2), BackColor = CafeTheme.SoftInputBg, BorderStyle = BorderStyle.FixedSingle, SizeMode = PictureBoxSizeMode.Zoom };

            photoGrid.Controls.Add(lblCheckInCaption, 0, 0);
            photoGrid.Controls.Add(lblCheckOutCaption, 1, 0);
            photoGrid.Controls.Add(picCheckIn, 0, 1);
            photoGrid.Controls.Add(picCheckOut, 1, 1);

            int by = 284;
            var lblBonusTitle = AdminUiHelper.CreateFieldLabel("Xét thưởng chuyên cần cho ca này (VNĐ)", 14, by);
            rightCard.Controls.Add(lblBonusTitle);
            txtBonus = new ModernTextBox { Location = new Point(14, by + 20), Size = new Size(364, 34), Placeholder = "VD: 20000 (hoặc 0 nếu chưa thưởng)" };
            by += 60;

            var lblBonusNoteTitle = AdminUiHelper.CreateFieldLabel("Ghi chú quản lý (tham khảo thưởng cuối tháng)", 14, by);
            rightCard.Controls.Add(lblBonusNoteTitle);
            txtBonusNote = new ModernTextBox { Location = new Point(14, by + 20), Size = new Size(364, 34), Placeholder = "VD: Đi sớm 10 phút, thưởng chuyên cần..." };
            by += 62;

            btnSaveBonus = new RoundedButton
            {
                Text = "LƯU THƯỞNG & GHI CHÚ",
                Location = new Point(14, by),
                Size = new Size(364, 38),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9.2f),
                Enabled = false
            };
            btnSaveBonus.Click += async (s, e) => await SaveBonusAsync();
            by += 44;

            btnForceCheckOut = new RoundedButton
            {
                Text = "Đóng ca hộ",
                Location = new Point(14, by),
                Size = new Size(177, 36),
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(185, 108, 32),
                Font = CafeTheme.FontBodyBold(9f),
                Enabled = false
            };
            btnForceCheckOut.Click += async (s, e) => await ForceCheckOutSelectedAsync();

            btnDeleteShift = new RoundedButton
            {
                Text = "Hủy ca nhầm",
                Location = new Point(201, by),
                Size = new Size(177, 36),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Font = CafeTheme.FontBodyBold(9f),
                Enabled = false
            };
            btnDeleteShift.Click += async (s, e) => await DeleteSelectedShiftAsync();

            rightCard.Controls.AddRange(new Control[] { lblAttTitle, lblAttMeta, badgeAttFaceVerify, photoGrid, txtBonus, txtBonusNote, btnSaveBonus, btnForceCheckOut, btnDeleteShift });

            void LayoutAttendanceRightCard()
            {
                int padX = CafeTheme.Scale(rightCard, 14);
                int gap = CafeTheme.Scale(rightCard, 10);
                int availW = rightCard.ClientSize.Width - (padX * 2);
                int targetW = Math.Max(CafeTheme.Scale(rightCard, 260), availW);
                lblAttTitle.Width = targetW;
                lblAttMeta.Width = targetW;
                badgeAttFaceVerify.Width = targetW;
                photoGrid.Width = targetW;
                txtBonus.Width = targetW;
                txtBonusNote.Width = targetW;
                btnSaveBonus.Width = targetW;
                int halfW = Math.Max(CafeTheme.Scale(rightCard, 100), (targetW - gap) / 2);
                btnForceCheckOut.Location = new Point(padX, btnForceCheckOut.Top);
                btnForceCheckOut.Width = halfW;
                btnDeleteShift.Location = new Point(padX + halfW + gap, btnDeleteShift.Top);
                btnDeleteShift.Width = targetW - halfW - gap;
            }
            rightCard.SizeChanged += (s, e) => LayoutAttendanceRightCard();
            rightCard.Layout += (s, e) => LayoutAttendanceRightCard();

            mainGrid.Controls.Add(leftCard, 0, 0);
            mainGrid.Controls.Add(rightCard, 1, 0);

            pnlAttendanceHost.Controls.Add(mainGrid);
            pnlAttendanceHost.Controls.Add(filterCard);
        }

        private void SwitchTab(bool showProfiles)
        {
            pnlProfilesHost.Visible = showProfiles;
            pnlAttendanceHost.Visible = !showProfiles;
            AdminUiHelper.SetTabButtonState(btnTabProfiles, showProfiles);
            AdminUiHelper.SetTabButtonState(btnTabAttendance, !showProfiles);
        }

        private async Task LoadStaffAsync()
        {
            string kw = Uri.EscapeDataString(txtSearch.Value.Trim());
            var res = await ApiService.GetAsync<List<StaffDto>>($"api/admin/staff?keyword={kw}");
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success || res.Data == null) return;

            _staffList = res.Data;
            BindStaffGrid(preserveSelectionId: _selectedStaff?.MaNV);
            PopulateAttendanceStaffFilter();
        }

        private void PopulateAttendanceStaffFilter()
        {
            int? currentFilter = (cboAttStaff.SelectedItem as StaffFilterOption)?.MaNV;
            cboAttStaff.Items.Clear();
            cboAttStaff.Items.Add(new StaffFilterOption(null, "Tất cả nhân viên"));
            foreach (var nv in _staffList)
                cboAttStaff.Items.Add(new StaffFilterOption(nv.MaNV, $"{nv.HoTen} ({nv.ChucVu})"));

            int idx = 0;
            if (currentFilter.HasValue)
            {
                for (int i = 0; i < cboAttStaff.Items.Count; i++)
                {
                    if (cboAttStaff.Items[i] is StaffFilterOption opt && opt.MaNV == currentFilter.Value)
                    {
                        idx = i;
                        break;
                    }
                }
            }
            cboAttStaff.SelectedIndex = idx;
        }

        private void BindStaffGrid(int? preserveSelectionId)
        {
            int onlineCount = _staffList.Count(x => x.TrangThai && x.IsOnline);
            int inShiftCount = _staffList.Count(x => x.TrangThai && x.IsInShift);
            badgePresenceSummary.Text = $"Hoạt động: {onlineCount} • Ca: {inShiftCount}";
            badgePresenceSummary.ApplyTone(onlineCount > 0 ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Neutral);

            _suppressSelection = true;
            try
            {
                dgvStaff.Rows.Clear();
                int rowToSelect = -1;
                foreach (var nv in _staffList)
                {
                    int idx = dgvStaff.Rows.Add(
                        nv.MaNV,
                        nv.HoTen,
                        nv.Username,
                        nv.SDT,
                        nv.ChucVu,
                        nv.CaLamViec ?? "-",
                        $"{nv.LuongTheoGio:N0} đ/h",
                        nv.HasRegisteredFace ? $"✓ {Math.Max(1, nv.RegisteredFaceCount)} ảnh" : "Chưa có",
                        nv.ActivityStatusText);

                    if (!nv.TrangThai)
                        dgvStaff.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(248, 240, 240);
                    else if (!nv.IsOnline)
                        dgvStaff.Rows[idx].DefaultCellStyle.BackColor = Color.FromArgb(248, 247, 245);

                    if (preserveSelectionId.HasValue && nv.MaNV == preserveSelectionId.Value)
                        rowToSelect = idx;
                }

                if (rowToSelect >= 0 && rowToSelect < dgvStaff.Rows.Count)
                    dgvStaff.Rows[rowToSelect].Selected = true;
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
            txtLuongTheoCa.Value = nv.LuongTheoGio.ToString("0");

            ResetShiftComboItems();
            if (!string.IsNullOrWhiteSpace(nv.CaLamViec))
            {
                string trimmedShift = nv.CaLamViec.Trim();
                int shiftIdx = -1;
                for (int i = 0; i < cboCaLamViec.Items.Count; i++)
                {
                    if (string.Equals(cboCaLamViec.Items[i]?.ToString(), trimmedShift, StringComparison.OrdinalIgnoreCase))
                    {
                        shiftIdx = i;
                        break;
                    }
                }
                if (shiftIdx < 0)
                {
                    cboCaLamViec.Items.Add(trimmedShift);
                    shiftIdx = cboCaLamViec.Items.Count - 1;
                }
                cboCaLamViec.SelectedIndex = shiftIdx;
            }
            else if (cboCaLamViec.Items.Count > 0)
            {
                cboCaLamViec.SelectedIndex = 0;
            }

            var roleMatch = RoleOptions.FirstOrDefault(r => r.RoleId == nv.RoleID);
            if (roleMatch != null) cboRole.SelectedItem = roleMatch;

            btnToggleLock.Text = nv.TrangThai ? "Khóa tài khoản" : "Mở khóa tài khoản";
            btnToggleLock.NormalColor = nv.TrangThai ? CafeTheme.WarningAmber : CafeTheme.SuccessGreen;
            btnToggleLock.Invalidate();

            _ = LoadSelectedStaffFaceAsync(nv);
        }

        private async Task LoadSelectedStaffFaceAsync(StaffDto nv)
        {
            int targetId = nv.MaNV;
            picStaffFace.Image = null;
            _staffFaceBmp?.Dispose();
            _staffFaceBmp = null;

            btnEnrollFace.Enabled = true;
            btnEnrollFace.Text = nv.HasRegisteredFace ? "Thêm / Đổi ảnh" : "Quét / Thêm ảnh";
            btnResetFace.Enabled = nv.HasRegisteredFace;

            if (nv.HasRegisteredFace)
            {
                int cnt = Math.Max(1, nv.RegisteredFaceCount);
                badgeStaffFace.Text = $"✓ {cnt}/5 ảnh mẫu";
                badgeStaffFace.ApplyTone(CafeTheme.SemanticTone.Success);
                lblStaffFaceInfo.Text = nv.FaceRegisteredAt.HasValue
                    ? $"Đã đăng ký {cnt}/5 ảnh mẫu AI\nCập nhật: {nv.FaceRegisteredAt.Value:dd/MM/yyyy HH:mm}"
                    : $"Đã đăng ký {cnt}/5 ảnh mẫu AI.";
            }
            else
            {
                badgeStaffFace.Text = "Chưa có mặt";
                badgeStaffFace.ApplyTone(CafeTheme.SemanticTone.Warning);
                lblStaffFaceInfo.Text = "Chưa đăng ký khuôn mặt — Nhân viên chưa thể đăng nhập cho đến khi Quản lý quét mặt hoặc tải ảnh.";
                return;
            }

            var res = await ApiService.GetAsync<StaffFaceProfileDto>($"api/admin/staff/{targetId}/face");
            if (IsDisposed || !IsHandleCreated || _selectedStaff?.MaNV != targetId) return;
            if (!res.Success || res.Data == null) return;

            var profile = res.Data;
            nv.HasRegisteredFace = profile.HasRegisteredFace;
            nv.FaceRegisteredAt = profile.NgayDangKy;
            nv.RegisteredFaceCount = profile.SampleCount;

            if (profile.HasRegisteredFace)
            {
                int total = Math.Max(1, profile.SampleCount);
                int camCount = profile.Samples.Count(s => s.NguonAnh.Equals("Webcam", StringComparison.OrdinalIgnoreCase));
                int upCount = profile.Samples.Count(s => s.NguonAnh.Equals("Upload", StringComparison.OrdinalIgnoreCase));
                string sourceSummary = (camCount > 0 || upCount > 0)
                    ? $" ({camCount} cam, {upCount} tải lên)"
                    : string.Empty;

                badgeStaffFace.Text = $"✓ {total}/{profile.MaxSamples} ảnh";
                badgeStaffFace.ApplyTone(CafeTheme.SemanticTone.Success);
                lblStaffFaceInfo.Text = profile.NgayDangKy.HasValue
                    ? $"{total}/{profile.MaxSamples} ảnh mẫu{sourceSummary}\nCập nhật: {profile.NgayDangKy.Value:dd/MM/yyyy HH:mm}"
                    : $"{total}/{profile.MaxSamples} ảnh mẫu{sourceSummary}";
                btnEnrollFace.Text = total < profile.MaxSamples ? "Thêm góc / Đổi" : "Đổi khuôn mặt";
                btnResetFace.Enabled = true;

                _staffFaceBmp?.Dispose();
                _staffFaceBmp = DecodeBase64Photo(profile.AnhKhuonMatMauBase64);
                picStaffFace.Image = _staffFaceBmp;
            }
            else
            {
                badgeStaffFace.Text = "Chưa có mặt";
                badgeStaffFace.ApplyTone(CafeTheme.SemanticTone.Warning);
                lblStaffFaceInfo.Text = "Chưa đăng ký khuôn mặt — Quản lý hãy quét trực tiếp hoặc tải ảnh để kích hoạt đăng nhập.";
                btnEnrollFace.Text = "Quét / Thêm ảnh";
                btnResetFace.Enabled = false;
            }
        }

        private async Task EnrollSelectedStaffFaceAsync()
        {
            if (_selectedStaff == null) return;
            var target = _selectedStaff;
            using var dlg = new FrmShiftCheckInDialog(target);
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
            {
                await LoadStaffAsync();
                var updated = _staffList.FirstOrDefault(x => x.MaNV == target.MaNV);
                if (updated != null)
                {
                    _selectedStaff = updated;
                    await LoadSelectedStaffFaceAsync(updated);
                }
            }
        }

        private async Task ResetSelectedStaffFaceAsync()
        {
            if (_selectedStaff == null || !_selectedStaff.HasRegisteredFace) return;
            var target = _selectedStaff;

            if (MessageBox.Show(
                FindForm(),
                $"Xóa toàn bộ ảnh khuôn mặt mẫu của nhân viên '{target.HoTen}' ({target.Username})?\n\n" +
                "Sau khi xóa, nhân viên này sẽ không thể đăng nhập cho đến khi Quản lý quét mặt hoặc tải ảnh chân dung mới.",
                "Xác nhận đặt lại khuôn mặt",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            btnResetFace.Enabled = false;
            try
            {
                var res = await ApiService.DeleteAsync<bool>($"api/admin/staff/{target.MaNV}/face");
                if (IsDisposed || !IsHandleCreated) return;

                NotificationService.Push(
                    res.Success ? "Đã đặt lại khuôn mặt" : "Không thể xóa khuôn mặt",
                    res.Message,
                    res.Success ? NotificationKind.Success : NotificationKind.Warning,
                    "staff");

                if (res.Success)
                {
                    await LoadStaffAsync();
                    var updated = _staffList.FirstOrDefault(x => x.MaNV == target.MaNV);
                    if (updated != null)
                    {
                        _selectedStaff = updated;
                        await LoadSelectedStaffFaceAsync(updated);
                    }
                }
            }
            finally
            {
                if (!IsDisposed && !btnResetFace.IsDisposed)
                    btnResetFace.Enabled = _selectedStaff?.HasRegisteredFace ?? false;
            }
        }

        private void DgvStaff_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            string colName = dgvStaff.Columns[e.ColumnIndex].Name;
            if (e.Value == null) return;

            if (colName == "KhuonMat")
            {
                string val = e.Value.ToString() ?? string.Empty;
                e.CellStyle!.ForeColor = val.StartsWith("✓") ? CafeTheme.SuccessGreen : CafeTheme.WarningAmber;
                e.CellStyle.Font = CafeTheme.FontBodyBold(8.6f);
                return;
            }

            if (colName != "TrangThai") return;
            string status = e.Value.ToString() ?? string.Empty;
            e.CellStyle!.ForeColor = status switch
            {
                "Đang trong ca" => CafeTheme.SuccessGreen,
                "Đang trong ca (ngoại tuyến)" => CafeTheme.WarningAmber,
                "Đang hoạt động" => CafeTheme.InfoBlue,
                "Đã khóa" => CafeTheme.DangerRed,
                _ => CafeTheme.TextSecondary
            };
            e.CellStyle.Font = CafeTheme.FontBodyBold(9.1f);
        }

        private void ResetShiftComboItems()
        {
            cboCaLamViec.Items.Clear();
            foreach (var def in ShiftSchedules.All)
                cboCaLamViec.Items.Add(def.Name);
            if (cboCaLamViec.Items.Count > 0)
                cboCaLamViec.SelectedIndex = 0;
        }

        private void SyncAttendanceDateIfMidnightCrossed()
        {
            DateTime today = DateTime.Today;
            if (today > _lastKnownToday)
            {
                if (dtpAttTo.Value.Date == _lastKnownToday)
                    dtpAttTo.Value = today;
                _lastKnownToday = today;
            }
        }

        private void ClearForm()
        {
            _selectedStaff = null;
            lblFormTitle.Text = "THÊM NHÂN VIÊN MỚI";
            txtHoTen.ClearValue();
            txtSdt.ClearValue();
            txtUsername.ClearValue();
            txtPassword.ClearValue();
            ResetShiftComboItems();
            cboRole.SelectedIndex = 1;
            txtChucVu.Value = "Thu ngân";
            txtLuongTheoCa.Value = "25000";
            btnToggleLock.Text = "Khóa / Mở tài khoản";
            btnToggleLock.NormalColor = CafeTheme.WarningAmber;
            btnToggleLock.Invalidate();
            picStaffFace.Image = null;
            _staffFaceBmp?.Dispose();
            _staffFaceBmp = null;
            badgeStaffFace.Text = "Chưa chọn NV";
            badgeStaffFace.ApplyTone(CafeTheme.SemanticTone.Neutral);
            lblStaffFaceInfo.Text = "Chọn một nhân viên trong bảng để xem, đăng ký hoặc đặt lại khuôn mặt danh tính duy nhất.";
            btnEnrollFace.Text = "Quét / Thêm ảnh";
            btnEnrollFace.Enabled = false;
            btnResetFace.Enabled = false;
            dgvStaff.ClearSelection();
        }

        private async Task SaveStaffAsync(bool isNew)
        {
            if (!isNew && _selectedStaff == null)
            {
                NotificationService.Push("Chưa chọn nhân viên", "Vui lòng chọn nhân viên cần sửa trong danh sách.", NotificationKind.Warning, "staff");
                return;
            }

            if (cboRole.SelectedItem is not RoleOption roleOpt) return;

            string salaryRaw = txtLuongTheoCa.Value.Replace(",", "").Replace(".", "").Replace(" ", "").Trim();
            if (!decimal.TryParse(salaryRaw, out decimal luongTheoGio) || luongTheoGio < 0)
            {
                NotificationService.Push("Lương theo giờ không hợp lệ", "Vui lòng nhập mức lương theo giờ hợp lệ (VD: 25000).", NotificationKind.Warning, "staff");
                return;
            }

            var req = new UpsertStaffRequest
            {
                HoTen = txtHoTen.Value.Trim(),
                SDT = txtSdt.Value.Trim(),
                Username = txtUsername.Value.Trim(),
                Password = string.IsNullOrWhiteSpace(txtPassword.Value) ? null : txtPassword.Value,
                RoleID = roleOpt.RoleId,
                ChucVu = string.IsNullOrWhiteSpace(txtChucVu.Value) ? roleOpt.DefaultTitle : txtChucVu.Value.Trim(),
                CaLamViec = cboCaLamViec.SelectedItem?.ToString(),
                LuongTheoGio = luongTheoGio,
                TrangThai = _selectedStaff?.TrangThai ?? true
            };

            int adminId = AppSession.CurrentUser?.UserId ?? 0;
            var res = isNew
                ? await ApiService.PostAsync<UpsertStaffRequest, StaffDto>("api/admin/staff", req)
                : await ApiService.PutAsync<UpsertStaffRequest, StaffDto>($"api/admin/staff/{_selectedStaff!.MaNV}?currentAdminId={adminId}", req);
            if (IsDisposed || !IsHandleCreated) return;

            if (!res.Success)
            {
                NotificationService.Push("Lưu nhân viên thất bại", res.Message, NotificationKind.Warning, "staff");
                return;
            }

            var createdStaff = isNew ? res.Data : null;
            NotificationService.Push(isNew ? "Đã thêm nhân viên" : "Đã cập nhật nhân viên", res.Message, NotificationKind.Success, "staff");
            ClearForm();
            await LoadStaffAsync();

            // Ngay sau khi tạo nhân viên mới: gợi ý Quản lý quét mặt trực tiếp hoặc tải 1-5 ảnh chân dung ngay
            if (createdStaff != null && !IsDisposed && IsHandleCreated)
            {
                if (MessageBox.Show(
                    FindForm(),
                    $"Đã tạo tài khoản nhân viên '{createdStaff.HoTen}' ({createdStaff.Username}) thành công!\n\n" +
                    "Nhân viên bắt buộc có hồ sơ khuôn mặt AI mới có thể đăng nhập & tự động vô ca.\n" +
                    "Bạn có muốn quét mặt trực tiếp trên máy này hoặc tải 1–5 ảnh chân dung của nhân viên ngay bây giờ không?",
                    "Đăng ký khuôn mặt cho nhân viên mới",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    using var enrollDlg = new FrmShiftCheckInDialog(createdStaff);
                    if (enrollDlg.ShowDialog(FindForm()) == DialogResult.OK)
                    {
                        await LoadStaffAsync();
                    }
                }
            }
        }

        private async Task ToggleLockAsync()
        {
            if (_selectedStaff == null)
            {
                NotificationService.Push("Chưa chọn nhân viên", "Vui lòng chọn nhân viên cần khóa/mở khóa.", NotificationKind.Warning, "staff");
                return;
            }

            int adminId = AppSession.CurrentUser?.UserId ?? 0;
            if (_selectedStaff.MaNV == adminId && _selectedStaff.TrangThai)
            {
                NotificationService.Push("Hành động bị chặn", "Không thể tự khóa tài khoản Quản lý đang đăng nhập!", NotificationKind.Warning, "staff");
                return;
            }

            var req = new ToggleStaffStatusRequest
            {
                TrangThai = !_selectedStaff.TrangThai,
                CurrentAdminId = adminId
            };

            var res = await ApiService.PostAsync<ToggleStaffStatusRequest, StaffDto>($"api/admin/staff/{_selectedStaff.MaNV}/toggle-status", req);
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success)
            {
                NotificationService.Push("Không thể đổi trạng thái tài khoản", res.Message, NotificationKind.Warning, "staff");
                return;
            }

            NotificationService.Push("Cập nhật tài khoản", res.Message, NotificationKind.Success, "staff");
            ClearForm();
            await LoadStaffAsync();
        }

        private async Task DeleteStaffAsync()
        {
            if (_selectedStaff == null)
            {
                NotificationService.Push("Chưa chọn nhân viên", "Vui lòng chọn nhân viên cần xóa.", NotificationKind.Warning, "staff");
                return;
            }

            int adminId = AppSession.CurrentUser?.UserId ?? 0;
            if (_selectedStaff.MaNV == adminId)
            {
                NotificationService.Push("Hành động bị chặn", "Không thể tự xóa tài khoản Quản lý đang đăng nhập!", NotificationKind.Warning, "staff");
                return;
            }

            if (MessageBox.Show(FindForm(), $"Xóa nhân viên '{_selectedStaff.HoTen}'?", "Xác nhận xóa", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var res = await ApiService.DeleteAsync<bool>($"api/admin/staff/{_selectedStaff.MaNV}?currentAdminId={adminId}");
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success)
            {
                NotificationService.Push("Không thể xóa nhân viên", res.Message, NotificationKind.Warning, "staff");
                return;
            }

            NotificationService.Push("Đã xóa nhân viên", res.Message, NotificationKind.Success, "staff");
            ClearForm();
            await LoadStaffAsync();
        }

        // ==================== TAB 2: CHẤM CÔNG & KHUÔN MẶT ====================

        private async Task LoadAttendanceAsync()
        {
            SyncAttendanceDateIfMidnightCrossed();
            if (dtpAttFrom.Value.Date > dtpAttTo.Value.Date)
            {
                NotificationService.Push("Khoảng ngày không hợp lệ", "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.", NotificationKind.Warning, "staff");
                return;
            }

            string fromStr = dtpAttFrom.Value.ToString("yyyy-MM-dd");
            string toStr = dtpAttTo.Value.ToString("yyyy-MM-dd");
            int? maNV = (cboAttStaff.SelectedItem as StaffFilterOption)?.MaNV;
            string url = $"api/shifts/history?from={fromStr}&to={toStr}" + (maNV.HasValue ? $"&maNV={maNV.Value}" : "");

            var res = await ApiService.GetAsync<List<ShiftAttendanceDto>>(url);
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success || res.Data == null)
            {
                NotificationService.Push("Lỗi tải chấm công", res.Message, NotificationKind.Warning, "staff");
                return;
            }

            _attendanceList = res.Data;
            _suppressAttSelection = true;
            try
            {
                dgvAttendance.Rows.Clear();
                foreach (var c in _attendanceList)
                {
                    string inText = $"{c.ThoiGianCheckIn:HH:mm} ({c.TrangThaiCheckIn})";
                    string outText = c.ThoiGianCheckOut.HasValue
                        ? $"{c.ThoiGianCheckOut.Value:HH:mm} ({c.TrangThaiCheckOut ?? "Đã ra"})"
                        : "Đang trong ca";
                    string durationText = c.ThoiGianCheckOut.HasValue
                        ? ShiftSchedules.FormatDuration(c.SoPhutLamThucTe)
                        : $"{ShiftSchedules.FormatDuration((int)Math.Max(0, (DateTime.Now - c.ThoiGianCheckIn).TotalMinutes))}*";
                    string salaryText = c.ThoiGianCheckOut.HasValue ? $"{c.LuongCa:N0} đ" : "Chờ tan ca";

                    dgvAttendance.Rows.Add(
                        c.MaChamCong,
                        c.NgayLam.ToString("dd/MM/yyyy"),
                        c.HoTen,
                        c.TenCa,
                        inText,
                        outText,
                        durationText,
                        salaryText,
                        $"{c.TienThuong:N0} đ");
                }
            }
            finally { _suppressAttSelection = false; }

            if (dgvAttendance.Rows.Count > 0)
            {
                dgvAttendance.Rows[0].Selected = true;
                DgvAttendance_SelectionChanged(null, EventArgs.Empty);
            }
            else
            {
                ClearAttendanceInspector();
            }
        }

        private void ClearAttendanceInspector()
        {
            _selectedAttendance = null;
            lblAttTitle.Text = "CHƯA CÓ LƯỢT CHẤM CÔNG TRONG KỲ";
            lblAttMeta.Text = "Nhân viên bấm nút 'Xác nhận vô ca' để xác thực khuôn mặt AI (1 tài khoản = 1 khuôn mặt duy nhất) và tính lương theo giờ.";
            badgeAttFaceVerify.Text = "● Chưa chọn lượt chấm công";
            badgeAttFaceVerify.ApplyTone(CafeTheme.SemanticTone.Neutral);
            lblCheckInCaption.Text = "Ảnh Check-in (Vô ca)";
            lblCheckOutCaption.Text = "Ảnh Check-out (Tan ca)";
            picCheckIn.Image = null;
            picCheckOut.Image = null;
            _checkInPhotoBmp?.Dispose();
            _checkInPhotoBmp = null;
            _checkOutPhotoBmp?.Dispose();
            _checkOutPhotoBmp = null;
            txtBonus.ClearValue();
            txtBonusNote.ClearValue();
            btnSaveBonus.Enabled = false;
            btnForceCheckOut.Enabled = false;
            btnDeleteShift.Enabled = false;
        }

        private async void DgvAttendance_SelectionChanged(object? sender, EventArgs e)
        {
            if (_suppressAttSelection || dgvAttendance.SelectedRows.Count == 0) return;
            int id = Convert.ToInt32(dgvAttendance.SelectedRows[0].Cells["MaChamCong"].Value);
            var item = _attendanceList.FirstOrDefault(x => x.MaChamCong == id);
            if (item == null) return;

            _selectedAttendance = item;
            string durInfo = item.ThoiGianCheckOut.HasValue
                ? $"Giờ làm: {ShiftSchedules.FormatDuration(item.SoPhutLamThucTe)} • Lương: {item.LuongCa:N0} đ"
                : $"Đơn giá: {item.DonGiaGio:N0} đ/h • Chờ tan ca";
            lblAttTitle.Text = $"{item.HoTen} — {item.TenCa} ({item.NgayLam:dd/MM/yyyy})";
            lblAttMeta.Text = $"Quy định: {item.GioBatDauCa} - {item.GioKetThucCa} ({item.DonGiaGio:N0} đ/h)  •  {durInfo}\n" +
                              $"Check-in: {item.ThoiGianCheckIn:HH:mm:ss} ({item.TrangThaiCheckIn})";
            lblCheckInCaption.Text = $"Vô ca {item.ThoiGianCheckIn:HH:mm} ({item.TrangThaiCheckIn})";
            lblCheckOutCaption.Text = item.ThoiGianCheckOut.HasValue
                ? $"Tan ca {item.ThoiGianCheckOut.Value:HH:mm} ({item.TrangThaiCheckOut})"
                : "Chưa check-out";

            string? inAuth = item.TrangThaiXacThucCheckIn;
            string? outAuth = item.TrangThaiXacThucCheckOut;
            if (!string.IsNullOrWhiteSpace(inAuth) && !string.IsNullOrWhiteSpace(outAuth))
            {
                badgeAttFaceVerify.Text = $"✓ AI xác thực: Vô ca {inAuth} • Tan ca {outAuth}";
                badgeAttFaceVerify.ApplyTone(CafeTheme.SemanticTone.Success);
            }
            else if (!string.IsNullOrWhiteSpace(inAuth))
            {
                badgeAttFaceVerify.Text = $"✓ AI xác thực vô ca: {inAuth}";
                badgeAttFaceVerify.ApplyTone(inAuth.Contains("Đăng ký") ? CafeTheme.SemanticTone.Info : CafeTheme.SemanticTone.Success);
            }
            else if (!string.IsNullOrWhiteSpace(outAuth))
            {
                badgeAttFaceVerify.Text = $"✓ AI xác thực tan ca: {outAuth}";
                badgeAttFaceVerify.ApplyTone(CafeTheme.SemanticTone.Success);
            }
            else
            {
                badgeAttFaceVerify.Text = "● Bản ghi cũ trước khi bật xác thực khuôn mặt AI";
                badgeAttFaceVerify.ApplyTone(CafeTheme.SemanticTone.Neutral);
            }
            _attToolTip.SetToolTip(badgeAttFaceVerify, badgeAttFaceVerify.Text);

            _attToolTip.SetToolTip(lblCheckInCaption, string.IsNullOrWhiteSpace(inAuth) ? lblCheckInCaption.Text : $"{lblCheckInCaption.Text} • {inAuth}");
            _attToolTip.SetToolTip(lblCheckOutCaption, string.IsNullOrWhiteSpace(outAuth) ? lblCheckOutCaption.Text : $"{lblCheckOutCaption.Text} • {outAuth}");

            txtBonus.Value = item.TienThuong.ToString("0");
            txtBonusNote.Value = item.GhiChuQuanLy ?? string.Empty;
            btnSaveBonus.Enabled = true;
            btnForceCheckOut.Enabled = !item.ThoiGianCheckOut.HasValue;
            btnDeleteShift.Enabled = true;

            picCheckIn.Image = null;
            picCheckOut.Image = null;
            _checkInPhotoBmp?.Dispose();
            _checkInPhotoBmp = null;
            _checkOutPhotoBmp?.Dispose();
            _checkOutPhotoBmp = null;

            var detailRes = await ApiService.GetAsync<ShiftAttendanceDto>($"api/shifts/{item.MaChamCong}/photos");
            if (IsDisposed || !IsHandleCreated || _selectedAttendance?.MaChamCong != id) return;
            if (!detailRes.Success || detailRes.Data == null) return;

            picCheckIn.Image = null;
            picCheckOut.Image = null;
            _checkInPhotoBmp?.Dispose();
            _checkOutPhotoBmp?.Dispose();
            _checkInPhotoBmp = DecodeBase64Photo(detailRes.Data.AnhCheckInBase64);
            _checkOutPhotoBmp = DecodeBase64Photo(detailRes.Data.AnhCheckOutBase64);
            picCheckIn.Image = _checkInPhotoBmp;
            picCheckOut.Image = _checkOutPhotoBmp;
        }

        private void DgvAttendance_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvAttendance.Columns[e.ColumnIndex].Name != "CheckIn" || e.Value == null) return;
            string txt = e.Value.ToString() ?? string.Empty;
            if (txt.Contains("Đi trễ"))
                e.CellStyle!.ForeColor = CafeTheme.DangerRed;
            else if (txt.Contains("Đi sớm") || txt.Contains("Đúng giờ"))
                e.CellStyle!.ForeColor = CafeTheme.SuccessGreen;
            e.CellStyle!.Font = CafeTheme.FontBodyBold(8.8f);
        }

        private static Bitmap? DecodeBase64Photo(string? base64)
        {
            if (string.IsNullOrWhiteSpace(base64)) return null;
            try
            {
                byte[] bytes = Convert.FromBase64String(base64);
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                return new Bitmap(img);
            }
            catch
            {
                return null;
            }
        }

        private async Task SaveBonusAsync()
        {
            if (_selectedAttendance == null) return;
            string raw = txtBonus.Value.Replace(",", "").Replace(".", "").Replace(" ", "").Trim();
            if (string.IsNullOrEmpty(raw)) raw = "0";
            if (!decimal.TryParse(raw, out decimal bonus) || bonus < 0)
            {
                NotificationService.Push("Tiền thưởng không hợp lệ", "Vui lòng nhập số tiền thưởng >= 0.", NotificationKind.Warning, "staff");
                return;
            }

            btnSaveBonus.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<UpdateShiftBonusRequest, ShiftAttendanceDto>(
                    $"api/shifts/{_selectedAttendance.MaChamCong}/bonus",
                    new UpdateShiftBonusRequest
                    {
                        TienThuong = bonus,
                        GhiChuQuanLy = string.IsNullOrWhiteSpace(txtBonusNote.Value) ? null : txtBonusNote.Value.Trim()
                    });
                if (IsDisposed || !IsHandleCreated) return;

                NotificationService.Push(
                    res.Success ? "Đã lưu thưởng chuyên cần" : "Không thể lưu thưởng",
                    res.Message,
                    res.Success ? NotificationKind.Success : NotificationKind.Warning,
                    "staff");

                if (res.Success)
                    await LoadAttendanceAsync();
            }
            finally
            {
                if (!btnSaveBonus.IsDisposed) btnSaveBonus.Enabled = _selectedAttendance != null;
            }
        }

        private async Task ForceCheckOutSelectedAsync()
        {
            if (_selectedAttendance == null || _selectedAttendance.ThoiGianCheckOut.HasValue) return;

            var target = _selectedAttendance;
            var def = ShiftSchedules.Resolve(target.TenCa);
            DateTime shiftEnd = target.NgayLam.Date + def.EndTime;
            DateTime defaultCheckOut = DateTime.Now <= shiftEnd ? DateTime.Now : shiftEnd;
            if (defaultCheckOut < target.ThoiGianCheckIn)
                defaultCheckOut = DateTime.Now >= target.ThoiGianCheckIn ? DateTime.Now : target.ThoiGianCheckIn;

            DateTime? pickedCheckOut = null;
            string? customNote = null;

            using (var dlg = new Form
            {
                Text = "Đóng ca hộ & Chốt giờ làm thực tế",
                ClientSize = new Size(430, 278),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = CafeTheme.CreamBg,
                Font = CafeTheme.FontBody(9.8f)
            })
            {
                var lblInfo = new Label
                {
                    Text = $"{target.HoTen} — {target.TenCa} ({target.GioBatDauCa} - {target.GioKetThucCa})\n" +
                           $"Vào ca: {target.ThoiGianCheckIn:HH:mm dd/MM/yyyy}  •  Đơn giá: {target.DonGiaGio:N0} đ/h",
                    Location = new Point(18, 14),
                    Size = new Size(394, 42),
                    Font = CafeTheme.FontBodyBold(9.2f),
                    ForeColor = CafeTheme.EspressoDark,
                    UseMnemonic = false
                };

                var lblPick = new Label
                {
                    Text = "Giờ tan ca thực tế:",
                    Location = new Point(18, 66),
                    AutoSize = true,
                    Font = CafeTheme.FontBodyBold(9.2f)
                };

                var dtpOut = new DateTimePicker
                {
                    Location = new Point(18, 90),
                    Size = new Size(394, 32),
                    Format = DateTimePickerFormat.Custom,
                    CustomFormat = "HH:mm:ss  dd/MM/yyyy",
                    Value = defaultCheckOut,
                    MinDate = target.ThoiGianCheckIn
                };

                var lblPreview = new Label
                {
                    Location = new Point(18, 130),
                    Size = new Size(394, 24),
                    Font = CafeTheme.FontBodyBold(9.4f),
                    ForeColor = CafeTheme.SuccessGreen
                };

                void UpdatePreview()
                {
                    var (mins, sal) = ShiftSchedules.CalculateWorkedPayroll(
                        def, target.NgayLam, target.ThoiGianCheckIn, dtpOut.Value, target.DonGiaGio);
                    lblPreview.Text = $"Dự kiến chốt: {ShiftSchedules.FormatDuration(mins)}  •  Lương thực lãnh: {sal:N0} đ";
                }
                dtpOut.ValueChanged += (_, _) => UpdatePreview();
                UpdatePreview();

                var txtNote = new ModernTextBox
                {
                    Location = new Point(18, 162),
                    Size = new Size(394, 38),
                    Placeholder = "Ghi chú đóng ca hộ (tùy chọn)..."
                };
                string curNote = txtBonusNote.Value.Trim();
                if (!string.IsNullOrEmpty(curNote) && !string.Equals(curNote, (target.GhiChuQuanLy ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                    txtNote.Value = curNote;

                var btnOk = new RoundedButton
                {
                    Text = "Xác nhận đóng ca",
                    Location = new Point(18, 216),
                    Size = new Size(216, 40),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover
                };
                btnOk.Click += (_, _) =>
                {
                    pickedCheckOut = dtpOut.Value;
                    customNote = string.IsNullOrWhiteSpace(txtNote.Value) ? null : txtNote.Value.Trim();
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };

                var btnCancel = new RoundedButton
                {
                    Text = "Hủy",
                    Location = new Point(246, 216),
                    Size = new Size(166, 40),
                    NormalColor = CafeTheme.EspressoMid,
                    HoverColor = CafeTheme.CoffeePrimary
                };
                btnCancel.Click += (_, _) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { lblInfo, lblPick, dtpOut, lblPreview, txtNote, btnOk, btnCancel });
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK || !pickedCheckOut.HasValue)
                    return;
            }

            btnForceCheckOut.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<ForceCheckOutShiftRequest, ShiftAttendanceDto>(
                    $"api/shifts/{target.MaChamCong}/force-checkout",
                    new ForceCheckOutShiftRequest
                    {
                        ThoiGianCheckOut = pickedCheckOut.Value,
                        GhiChuQuanLy = customNote
                    });
                if (IsDisposed || !IsHandleCreated) return;

                NotificationService.Push(
                    res.Success ? "Đã đóng ca hộ" : "Không thể đóng ca hộ",
                    res.Message,
                    res.Success ? NotificationKind.Success : NotificationKind.Warning,
                    "staff");

                if (res.Success)
                    await Task.WhenAll(LoadAttendanceAsync(), LoadStaffAsync());
            }
            finally
            {
                if (!IsDisposed && !btnForceCheckOut.IsDisposed)
                    btnForceCheckOut.Enabled = _selectedAttendance != null && !_selectedAttendance.ThoiGianCheckOut.HasValue;
            }
        }

        private async Task DeleteSelectedShiftAsync()
        {
            if (_selectedAttendance == null) return;

            var target = _selectedAttendance;
            if (MessageBox.Show(
                FindForm(),
                $"Hủy và xóa vĩnh viễn lượt chấm công #{target.MaChamCong} của '{target.HoTen}' ({target.TenCa} — {target.NgayLam:dd/MM/yyyy})?\n\nThao tác này dùng để xóa ca chấm công nhầm và sẽ cập nhật lại trạng thái nhân viên.",
                "Xác nhận hủy ca nhầm",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            btnDeleteShift.Enabled = false;
            try
            {
                var res = await ApiService.DeleteAsync<bool>($"api/shifts/{target.MaChamCong}");
                if (IsDisposed || !IsHandleCreated) return;
                NotificationService.Push(
                    res.Success ? "Đã hủy ca chấm công" : "Không thể hủy ca chấm công",
                    res.Message,
                    res.Success ? NotificationKind.Success : NotificationKind.Warning,
                    "staff");

                if (res.Success)
                    await Task.WhenAll(LoadAttendanceAsync(), LoadStaffAsync());
            }
            finally
            {
                if (!IsDisposed && !btnDeleteShift.IsDisposed)
                    btnDeleteShift.Enabled = _selectedAttendance != null;
            }
        }
    }
}
