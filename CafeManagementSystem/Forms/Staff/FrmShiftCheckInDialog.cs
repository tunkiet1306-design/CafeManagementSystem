using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using FlashCap;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CafeManagementSystem.Forms.Staff
{
    public class FrmShiftCheckInDialog : Form
    {
        private static readonly Font SubmitFont = new("Segoe UI", 10.2f, FontStyle.Bold);

        private readonly bool _isCheckOut;
        private readonly StaffCurrentShiftDto? _shiftState;
        private readonly StaffDto? _enrollTargetStaff;
        private readonly bool _isAdminEnrollMode;
        private readonly bool _canUploadPhoto;
        private readonly ToolTip _toolTip = new();

        private ComboBox? cboShift;
        private ComboBox cboCamera = null!;
        private PictureBox picCamera = null!;
        private PillBadge badgeFaceState = null!;
        private Label? lblCameraInfo;
        private Label lblInlineError = null!;
        private ModernTextBox? txtNote;
        private RoundedButton btnCapture = null!;
        private RoundedButton btnRetake = null!;
        private RoundedButton btnPickFile = null!;
        private RoundedButton btnSubmit = null!;

        private List<CaptureDeviceDescriptor> _cameras = new();
        private CaptureDevice? _device;
        private Bitmap? _liveFrame;
        private Bitmap? _capturedFrame;
        private string? _capturedBase64;
        private string _photoSource = "Webcam";
        private volatile bool _isClosing;
        private volatile bool _isCaptured;
        private volatile bool _faceDetected;
        private bool _cameraStopped;
        private bool _isStoppingCamera;
        private int _uiUpdatePending;
        private long _lastFrameTick;
        private int _cameraInitGen;

        public ShiftAttendanceDto? CompletedRecord { get; private set; }
        public StaffFaceProfileDto? EnrolledFaceProfile { get; private set; }

        public FrmShiftCheckInDialog(StaffCurrentShiftDto shiftState, bool isCheckOut)
        {
            _shiftState = shiftState;
            _isCheckOut = isCheckOut;
            _isAdminEnrollMode = false;
            _canUploadPhoto = AppSession.CurrentUser?.RoleId == 1;
            DoubleBuffered = true;
            BuildUI();

            Shown += async (s, e) => await InitializeCamerasAsync();
            FormClosing += FrmShiftCheckInDialog_FormClosing;
        }

        /// <summary>
        /// Chế độ Quản lý đăng ký / cập nhật khuôn mặt danh tính duy nhất cho một nhân viên cụ thể.
        /// </summary>
        public FrmShiftCheckInDialog(StaffDto enrollTargetStaff)
        {
            _enrollTargetStaff = enrollTargetStaff;
            _isAdminEnrollMode = true;
            _isCheckOut = false;
            _canUploadPhoto = AppSession.CurrentUser?.RoleId == 1;
            DoubleBuffered = true;
            BuildUI();

            Shown += async (s, e) => await InitializeCamerasAsync();
            FormClosing += FrmShiftCheckInDialog_FormClosing;
        }

        private string DefaultSubmitButtonText => _isAdminEnrollMode
            ? (_enrollTargetStaff!.HasRegisteredFace ? "CẬP NHẬT KHUÔN MẶT GỐC" : "ĐĂNG KÝ KHUÔN MẶT GỐC")
            : (_isCheckOut ? "XÁC NHẬN TAN CA" : "XÁC NHẬN VÔ CA");

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            Text = _isAdminEnrollMode
                ? $"Đăng ký khuôn mặt danh tính ({_enrollTargetStaff!.HoTen}) — The UIT Coffee"
                : (_isCheckOut
                    ? "Xác nhận tan ca (Xác thực khuôn mặt AI) — The UIT Coffee"
                    : "Xác nhận vô ca (Xác thực khuôn mặt AI) — The UIT Coffee");
            ClientSize = new Size(786, 616);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // Header
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };
            header.Controls.Add(new Label
            {
                Text = _isAdminEnrollMode
                    ? "ĐĂNG KÝ KHUÔN MẶT DANH TÍNH DUY NHẤT (AI)"
                    : (_isCheckOut ? "XÁC NHẬN TAN CA — XÁC THỰC KHUÔN MẶT AI" : "XÁC NHẬN VÔ CA — XÁC THỰC KHUÔN MẶT AI"),
                Font = CafeTheme.FontHeading(13.2f),
                ForeColor = Color.White,
                Location = new Point(22, 11),
                AutoSize = true
            });
            header.Controls.Add(new Label
            {
                Text = _isAdminEnrollMode
                    ? $"Nhân viên: {_enrollTargetStaff!.HoTen} ({_enrollTargetStaff.Username})  •  {_enrollTargetStaff.ChucVu}  •  1 tài khoản = 1 khuôn mặt duy nhất"
                    : $"{user.FullName} ({user.RoleName})  •  Đơn giá: {_shiftState!.LuongTheoGio:N0} đ/giờ  •  {DateTime.Now:HH:mm dd/MM/yyyy}",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 41),
                Size = new Size(740, 20),
                UseMnemonic = false
            });

            // Main 2-column layout
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 18),
                ColumnCount = 2,
                RowCount = 1,
                BackColor = CafeTheme.CreamBg
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));

            // LEFT: Camera preview & face overlay
            var camCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 12, 0),
                Padding = new Padding(14),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var camTop = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Color.Transparent };
            camTop.Controls.Add(new Label
            {
                Text = "Camera:",
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 6),
                AutoSize = true
            });
            cboCamera = new ComboBox
            {
                Location = new Point(66, 3),
                Size = new Size(310, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = CafeTheme.FontSmall(8.8f)
            };
            cboCamera.SelectedIndexChanged += async (s, e) =>
            {
                if (!_isClosing && !_isCaptured && cboCamera.SelectedIndex >= 0 && cboCamera.SelectedIndex < _cameras.Count)
                    await StartCameraAsync(_cameras[cboCamera.SelectedIndex]);
            };
            camTop.Controls.Add(cboCamera);

            var camBottom = new Panel { Dock = DockStyle.Bottom, Height = 92, Padding = new Padding(0, 8, 0, 0), BackColor = Color.Transparent };
            badgeFaceState = new PillBadge
            {
                Text = "● Đang khởi động camera...",
                Dock = DockStyle.Top,
                Height = 28,
                Font = CafeTheme.FontBodyBold(8.6f)
            };
            badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);

            var btnRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 46,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 2, 0, 0),
                BackColor = Color.Transparent
            };
            btnCapture = new RoundedButton
            {
                Text = "Chụp khuôn mặt",
                Size = new Size(154, 40),
                Margin = new Padding(0, 0, 8, 0),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(9.2f),
                Enabled = false
            };
            btnCapture.Click += (s, e) => CaptureCurrentFrame();

            btnRetake = new RoundedButton
            {
                Text = "Chụp lại",
                Size = new Size(116, 40),
                Margin = new Padding(0, 0, 8, 0),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(9f),
                Visible = false
            };
            btnRetake.Click += async (s, e) => await RetakeAsync();

            btnPickFile = new RoundedButton
            {
                Text = "Chọn ảnh từ máy",
                Size = new Size(142, 40),
                Margin = new Padding(0),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.BorderNormal,
                ForeColor = CafeTheme.EspressoDark,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Font = CafeTheme.FontSmall(8.6f),
                Visible = _canUploadPhoto,
                Enabled = _canUploadPhoto
            };
            btnPickFile.Click += (s, e) => PickPhotoFromFile();

            btnRow.Controls.AddRange(new Control[] { btnCapture, btnRetake, btnPickFile });
            camBottom.Controls.Add(btnRow);
            camBottom.Controls.Add(badgeFaceState);

            picCamera = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(28, 22, 19),
                SizeMode = PictureBoxSizeMode.Zoom
            };
            picCamera.Paint += PicCamera_Paint;

            camCard.Controls.Add(picCamera);
            camCard.Controls.Add(camBottom);
            camCard.Controls.Add(camTop);

            // RIGHT: Shift details & Confirm action
            var infoCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var pnlInfoScroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(16, 14, 16, 8),
                BackColor = Color.Transparent
            };

            int y = 14;
            int cardW = 268;
            pnlInfoScroll.Controls.Add(new Label
            {
                Text = _isAdminEnrollMode
                    ? "HỒ SƠ ĐỊNH DANH KHUÔN MẶT"
                    : (_isCheckOut ? "THÔNG TIN TAN CA" : "THÔNG TIN CA LÀM VIỆC"),
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, y),
                AutoSize = true
            });
            y += 30;

            if (_isAdminEnrollMode)
            {
                var target = _enrollTargetStaff!;
                var staffBox = new RoundedPanel
                {
                    Location = new Point(16, y),
                    Size = new Size(cardW, 96),
                    BorderRadius = 10,
                    FillColor = CafeTheme.CreamBg,
                    BorderColor = CafeTheme.BorderNormal
                };
                staffBox.Controls.Add(new Label
                {
                    Text = $"{target.HoTen} (#{target.MaNV})",
                    Font = CafeTheme.FontBodyBold(9.8f),
                    ForeColor = CafeTheme.EspressoDark,
                    Location = new Point(12, 10),
                    Size = new Size(cardW - 24, 22),
                    UseMnemonic = false
                });
                staffBox.Controls.Add(new Label
                {
                    Text = $"Tài khoản: {target.Username}  •  {target.ChucVu}",
                    Font = CafeTheme.FontSmall(8.6f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(12, 36),
                    Size = new Size(cardW - 24, 20),
                    UseMnemonic = false
                });
                staffBox.Controls.Add(new Label
                {
                    Text = target.HasRegisteredFace
                        ? $"Trạng thái: Đã đăng ký ({target.FaceRegisteredAt:dd/MM/yyyy HH:mm})"
                        : "Trạng thái: Chưa đăng ký khuôn mặt gốc",
                    Font = CafeTheme.FontSmall(8.4f),
                    ForeColor = target.HasRegisteredFace ? CafeTheme.SuccessGreen : CafeTheme.WarningAmber,
                    Location = new Point(12, 62),
                    Size = new Size(cardW - 24, 22),
                    UseMnemonic = false
                });
                pnlInfoScroll.Controls.Add(staffBox);
                y += 108;

                var ruleBox = new RoundedPanel
                {
                    Location = new Point(16, y),
                    Size = new Size(cardW, 152),
                    BorderRadius = 10,
                    FillColor = CafeTheme.SoftInfoBg,
                    BorderColor = CafeTheme.SoftInfoBorder
                };
                ruleBox.Controls.Add(new Label
                {
                    Text = "Quy tắc xác thực danh tính (1-1):",
                    Font = CafeTheme.FontBodyBold(8.8f),
                    ForeColor = CafeTheme.SoftInfoText,
                    Location = new Point(10, 10),
                    AutoSize = true
                });
                ruleBox.Controls.Add(new Label
                {
                    Text = "• Chỉ chấp nhận ảnh có DUY NHẤT 1 khuôn mặt rõ nét, nhìn thẳng và đủ sáng.\n" +
                           "• Mỗi tài khoản chỉ được gắn cố định 1 khuôn mặt duy nhất.\n" +
                           "• Hệ thống tự chặn nếu khuôn mặt này đã đăng ký cho tài khoản nhân viên khác.",
                    Font = CafeTheme.FontSmall(8.3f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(10, 32),
                    Size = new Size(cardW - 20, 112),
                    UseMnemonic = false
                });
                pnlInfoScroll.Controls.Add(ruleBox);
                y += 162;
            }
            else
            {
                // Thẻ trạng thái xác thực danh tính khuôn mặt AI
                bool hasFace = _shiftState!.HasRegisteredFace;
                var identityBox = new RoundedPanel
                {
                    Location = new Point(16, y),
                    Size = new Size(cardW, 74),
                    BorderRadius = 10,
                    FillColor = hasFace ? CafeTheme.SoftSuccessBg : CafeTheme.SoftWarningBg,
                    BorderColor = hasFace ? CafeTheme.SoftSuccessBorder : CafeTheme.SoftWarningBorder
                };
                identityBox.Controls.Add(new Label
                {
                    Text = hasFace ? "✓ Đã định danh khuôn mặt duy nhất" : "⚠ Tài khoản chưa đăng ký khuôn mặt gốc",
                    Font = CafeTheme.FontBodyBold(8.7f),
                    ForeColor = hasFace ? CafeTheme.SoftSuccessText : CafeTheme.SoftWarningText,
                    Location = new Point(10, 7),
                    Size = new Size(cardW - 20, 18),
                    UseMnemonic = false
                });
                identityBox.Controls.Add(new Label
                {
                    Text = hasFace
                        ? $"Đăng ký: {_shiftState.FaceRegisteredAt:dd/MM/yyyy HH:mm}. AI sẽ đối chiếu khớp chính chủ (không thể dùng khuôn mặt khác)."
                        : "Ảnh chụp hợp lệ lần này (duy nhất 1 khuôn mặt) sẽ được khóa cố định cho tài khoản.",
                    Font = CafeTheme.FontSmall(8.0f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(10, 27),
                    Size = new Size(cardW - 20, 42),
                    UseMnemonic = false
                });
                pnlInfoScroll.Controls.Add(identityBox);
                y += 82;

                if (!_isCheckOut)
                {
                    pnlInfoScroll.Controls.Add(new Label
                    {
                        Text = "Chọn ca làm việc hôm nay:",
                        Font = CafeTheme.FontBodyBold(9.2f),
                        ForeColor = CafeTheme.TextPrimary,
                        Location = new Point(16, y),
                        AutoSize = true
                    });
                    y += 22;

                    cboShift = new ComboBox
                    {
                        Location = new Point(16, y),
                        Size = new Size(cardW, 32),
                        DropDownStyle = ComboBoxStyle.DropDownList,
                        Font = CafeTheme.FontBody(9.6f)
                    };
                    foreach (var def in ShiftSchedules.All)
                        cboShift.Items.Add(def.DisplayLabel);

                    int defaultIdx = Array.FindIndex(ShiftSchedules.All, d => d.Name.Equals(_shiftState.DefaultShiftName, StringComparison.OrdinalIgnoreCase));
                    cboShift.SelectedIndex = defaultIdx >= 0 ? defaultIdx : 0;
                    pnlInfoScroll.Controls.Add(cboShift);
                    y += 38;
                }
                else if (_shiftState.ActiveShift != null)
                {
                    var active = _shiftState.ActiveShift;
                    var activeBox = new RoundedPanel
                    {
                        Location = new Point(16, y),
                        Size = new Size(cardW, 86),
                        BorderRadius = 10,
                        FillColor = CafeTheme.CreamBg,
                        BorderColor = CafeTheme.BorderNormal
                    };
                    activeBox.Controls.Add(new Label
                    {
                        Text = $"{active.TenCa} ({active.GioBatDauCa} - {active.GioKetThucCa})",
                        Font = CafeTheme.FontBodyBold(9.6f),
                        ForeColor = CafeTheme.EspressoDark,
                        Location = new Point(12, 8),
                        Size = new Size(cardW - 24, 21)
                    });
                    var shiftDef = ShiftSchedules.Resolve(active.TenCa);
                    var (estMins, estPay) = ShiftSchedules.CalculateWorkedPayroll(
                        shiftDef, active.NgayLam, active.ThoiGianCheckIn, DateTime.Now, active.DonGiaGio > 0 ? active.DonGiaGio : _shiftState.LuongTheoGio);

                    activeBox.Controls.Add(new Label
                    {
                        Text = $"Vào: {active.ThoiGianCheckIn:HH:mm:ss} ({active.TrangThaiCheckIn}) • {(active.DonGiaGio > 0 ? active.DonGiaGio : _shiftState.LuongTheoGio):N0} đ/h",
                        Font = CafeTheme.FontSmall(8.4f),
                        ForeColor = CafeTheme.TextPrimary,
                        Location = new Point(12, 33),
                        Size = new Size(cardW - 24, 20)
                    });
                    activeBox.Controls.Add(new Label
                    {
                        Text = $"Tạm tính: {estPay:N0} đ ({ShiftSchedules.FormatDuration(estMins)})",
                        Font = CafeTheme.FontSmall(8.4f),
                        ForeColor = CafeTheme.SuccessGreen,
                        Location = new Point(12, 56),
                        Size = new Size(cardW - 24, 20)
                    });
                    pnlInfoScroll.Controls.Add(activeBox);
                    y += 94;
                }

                // Policy note card
                var noteBox = new RoundedPanel
                {
                    Location = new Point(16, y),
                    Size = new Size(cardW, 84),
                    BorderRadius = 10,
                    FillColor = Color.FromArgb(245, 249, 255),
                    BorderColor = Color.FromArgb(196, 218, 244)
                };
                noteBox.Controls.Add(new Label
                {
                    Text = "Tính lương theo giờ thực tế:",
                    Font = CafeTheme.FontBodyBold(8.6f),
                    ForeColor = CafeTheme.InfoBlue,
                    Location = new Point(10, 7),
                    AutoSize = true
                });
                noteBox.Controls.Add(new Label
                {
                    Text = "Lương = Thời gian làm trong khung giờ ca × Đơn giá/giờ (làm tròn 1.000 đ). Bấm Tan ca khi hết giờ hoặc báo Quản lý đóng ca hộ nếu quên.",
                    Font = CafeTheme.FontSmall(8.0f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(10, 26),
                    Size = new Size(cardW - 20, 52)
                });
                pnlInfoScroll.Controls.Add(noteBox);
                y += 92;

                pnlInfoScroll.Controls.Add(new Label
                {
                    Text = "Ghi chú thêm (tùy chọn):",
                    Font = CafeTheme.FontBodyBold(8.8f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(16, y),
                    AutoSize = true
                });
                txtNote = new ModernTextBox
                {
                    Location = new Point(16, y + 20),
                    Size = new Size(cardW, 36),
                    Placeholder = "VD: Đổi ca hộ, kẹt xe 5 phút..."
                };
                pnlInfoScroll.Controls.Add(txtNote);
                y += 62;

                lblCameraInfo = new Label
                {
                    Text = $"Tháng này: {_shiftState.ShiftsThisMonth} ca • Dự tính {_shiftState.EstimatedSalaryThisMonth:N0} đ",
                    Font = CafeTheme.FontSmall(8.3f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(16, y),
                    Size = new Size(cardW, 22)
                };
                pnlInfoScroll.Controls.Add(lblCameraInfo);
            }

            var pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 126,
                Padding = new Padding(16, 4, 16, 14),
                BackColor = Color.Transparent
            };

            lblInlineError = new Label
            {
                Text = string.Empty,
                Font = CafeTheme.FontSmall(8.3f),
                ForeColor = CafeTheme.DangerRed,
                Dock = DockStyle.Top,
                Height = 58,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            btnSubmit = new RoundedButton
            {
                Text = DefaultSubmitButtonText,
                Dock = DockStyle.Bottom,
                Height = 46,
                NormalColor = _isAdminEnrollMode
                    ? CafeTheme.CoffeePrimary
                    : (_isCheckOut ? CafeTheme.WarningAmber : CafeTheme.SuccessGreen),
                HoverColor = _isAdminEnrollMode
                    ? CafeTheme.CoffeeHover
                    : (_isCheckOut ? Color.FromArgb(185, 108, 32) : CafeTheme.SuccessHover),
                Font = SubmitFont
            };
            btnSubmit.Click += async (s, e) => await SubmitShiftAsync();

            pnlBottom.Controls.Add(btnSubmit);
            pnlBottom.Controls.Add(lblInlineError);

            infoCard.Controls.Add(pnlInfoScroll);
            infoCard.Controls.Add(pnlBottom);
            pnlInfoScroll.BringToFront();

            body.Controls.Add(camCard, 0, 0);
            body.Controls.Add(infoCard, 1, 0);

            Controls.Add(body);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private async Task InitializeCamerasAsync()
        {
            try
            {
                var devices = await Task.Run(() =>
                {
                    var cap = new CaptureDevices();
                    return cap.EnumerateDescriptors()
                        .Where(d => d.Characteristics != null && d.Characteristics.Length > 0)
                        .ToList();
                });

                if (_isClosing || IsDisposed) return;

                _cameras = devices;
                cboCamera.Items.Clear();

                if (_cameras.Count == 0)
                {
                    cboCamera.Items.Add("Không tìm thấy webcam");
                    cboCamera.SelectedIndex = 0;
                    cboCamera.Enabled = false;
                    btnCapture.Enabled = false;
                    badgeFaceState.Text = _canUploadPhoto
                        ? "Không phát hiện webcam — Hãy chọn ảnh từ máy tính"
                        : "Không phát hiện webcam — Vui lòng kết nối webcam để chấm công";
                    badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Warning);
                    return;
                }

                foreach (var d in _cameras)
                    cboCamera.Items.Add(string.IsNullOrWhiteSpace(d.Name) ? "Camera mặc định" : d.Name);

                cboCamera.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                if (_isClosing || IsDisposed) return;
                badgeFaceState.Text = _canUploadPhoto
                    ? "Camera không khả dụng — Hãy chọn ảnh từ máy"
                    : "Camera không khả dụng — Vui lòng kiểm tra webcam";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Warning);
                lblInlineError.Text = $"Không mở được camera: {ex.Message}";
            }
        }

        private async Task StartCameraAsync(CaptureDeviceDescriptor descriptor)
        {
            int gen = Interlocked.Increment(ref _cameraInitGen);
            await StopCameraAsync();
            if (_isClosing || IsDisposed || gen != _cameraInitGen) return;

            CaptureDevice? opened = null;
            try
            {
                var chosen = descriptor.Characteristics
                    .Where(c => c.PixelFormat != PixelFormats.Unknown && c.Width >= 320 && c.Height >= 240)
                    .OrderBy(c => Math.Abs(c.Width - 640))
                    .ThenBy(c => c.PixelFormat == PixelFormats.JPEG ? 0 : (c.PixelFormat == PixelFormats.RGB24 || c.PixelFormat == PixelFormats.RGB32 ? 1 : 2))
                    .FirstOrDefault() ?? descriptor.Characteristics[0];

                opened = await descriptor.OpenAsync(chosen, OnFrameArrived);
                if (_isClosing || IsDisposed || gen != _cameraInitGen)
                {
                    await DisposeCaptureDeviceAsync(opened);
                    return;
                }

                await opened.StartAsync();
                if (_isClosing || IsDisposed || gen != _cameraInitGen)
                {
                    await DisposeCaptureDeviceAsync(opened);
                    return;
                }

                _device = opened;
                opened = null;

                btnCapture.Enabled = true;
                badgeFaceState.Text = "● Đưa khuôn mặt vào chính giữa khung hình (đủ sáng)";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);
            }
            catch (Exception ex)
            {
                await DisposeCaptureDeviceAsync(opened);
                _device = null;

                if (_isClosing || IsDisposed || gen != _cameraInitGen) return;
                btnCapture.Enabled = false;
                badgeFaceState.Text = _canUploadPhoto
                    ? "Camera đang bận — Có thể chọn ảnh từ máy"
                    : "Camera đang bận — Vui lòng đóng ứng dụng khác đang dùng webcam";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Warning);
                lblInlineError.Text = $"Không khởi động được camera: {ex.Message}";
            }
        }

        private void OnFrameArrived(PixelBufferScope bufferScope)
        {
            if (_isClosing || _isCaptured) return;

            long nowTick = Environment.TickCount64;
            if (nowTick - Interlocked.Read(ref _lastFrameTick) < 250) return;
            if (Interlocked.CompareExchange(ref _uiUpdatePending, 1, 0) != 0) return;
            Interlocked.Exchange(ref _lastFrameTick, nowTick);

            Bitmap? frame = null;
            try
            {
                byte[] imgBytes = bufferScope.Buffer.ExtractImage();
                if (imgBytes == null || imgBytes.Length == 0)
                {
                    Interlocked.Exchange(ref _uiUpdatePending, 0);
                    return;
                }

                using var ms = new MemoryStream(imgBytes);
                using var decoded = new Bitmap(ms);
                frame = new Bitmap(decoded);
                frame.RotateFlip(RotateFlipType.RotateNoneFlipX);

                bool hasFace = AnalyzeFaceInCenterOval(frame);

                if (_isClosing || _isCaptured || !IsHandleCreated || IsDisposed)
                {
                    frame.Dispose();
                    frame = null;
                    Interlocked.Exchange(ref _uiUpdatePending, 0);
                    return;
                }

                Bitmap capturedForUi = frame;
                frame = null;
                try
                {
                    BeginInvoke(() =>
                    {
                        try
                        {
                            if (_isClosing || _isCaptured || !IsHandleCreated || IsDisposed)
                            {
                                capturedForUi.Dispose();
                                return;
                            }

                            var old = _liveFrame;
                            _liveFrame = capturedForUi;
                            picCamera.Image = _liveFrame;
                            old?.Dispose();

                            if (_faceDetected != hasFace)
                            {
                                _faceDetected = hasFace;
                                badgeFaceState.Text = hasFace
                                    ? "Khung hình đủ sáng & rõ — Bấm 'Chụp khuôn mặt'"
                                    : "● Đưa khuôn mặt vào chính giữa khung hình (đủ sáng)";
                                badgeFaceState.ApplyTone(hasFace ? CafeTheme.SemanticTone.Success : CafeTheme.SemanticTone.Info);
                            }
                            picCamera.Invalidate();
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _uiUpdatePending, 0);
                        }
                    });
                }
                catch
                {
                    capturedForUi.Dispose();
                    Interlocked.Exchange(ref _uiUpdatePending, 0);
                }
            }
            catch
            {
                frame?.Dispose();
                Interlocked.Exchange(ref _uiUpdatePending, 0);
            }
        }

        /// <summary>
        /// Phân tích nhanh ánh sáng và độ tương phản vùng hình oval chính giữa khung camera bằng LockBits (24bpp BGR).
        /// </summary>
        private static bool AnalyzeFaceInCenterOval(Bitmap bmp)
        {
            BitmapData? data = null;
            try
            {
                int w = bmp.Width;
                int h = bmp.Height;
                if (w < 60 || h < 60) return false;

                int x0 = (int)(w * 0.28);
                int x1 = (int)(w * 0.72);
                int y0 = (int)(h * 0.16);
                int y1 = (int)(h * 0.80);

                int stepX = Math.Max(4, (x1 - x0) / 24);
                int stepY = Math.Max(4, (y1 - y0) / 24);

                data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                int stride = data.Stride;
                int absStride = Math.Abs(stride);
                byte[] buffer = new byte[absStride * h];

                if (stride > 0)
                {
                    Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);
                }
                else
                {
                    for (int row = 0; row < h; row++)
                        Marshal.Copy(IntPtr.Add(data.Scan0, row * stride), buffer, row * absStride, absStride);
                }

                int totalSamples = 0;
                int skinSamples = 0;
                double sumY = 0;
                double sumY2 = 0;

                for (int py = y0; py < y1; py += stepY)
                {
                    int rowOffset = py * absStride;
                    for (int px = x0; px < x1; px += stepX)
                    {
                        int idx = rowOffset + px * 3;
                        byte b = buffer[idx];
                        byte g = buffer[idx + 1];
                        byte r = buffer[idx + 2];

                        double yVal = 0.299 * r + 0.587 * g + 0.114 * b;
                        double cb = 128 - 0.168736 * r - 0.331264 * g + 0.5 * b;
                        double cr = 128 + 0.5 * r - 0.418688 * g - 0.081312 * b;

                        totalSamples++;
                        sumY += yVal;
                        sumY2 += yVal * yVal;

                        if (yVal > 45 && cb >= 75 && cb <= 130 && cr >= 130 && cr <= 178)
                            skinSamples++;
                    }
                }

                if (totalSamples == 0) return false;
                double meanY = sumY / totalSamples;
                double variance = (sumY2 / totalSamples) - (meanY * meanY);
                double skinRatio = skinSamples / (double)totalSamples;

                return skinRatio >= 0.08 && variance >= 120.0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (data != null)
                {
                    try { bmp.UnlockBits(data); } catch { }
                }
            }
        }

        private void PicCamera_Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = picCamera.Width;
            int h = picCamera.Height;
            if (w < 40 || h < 40) return;

            if (picCamera.Image == null)
            {
                using var f = CafeTheme.FontBody(9.5f);
                using var br = new SolidBrush(Color.FromArgb(205, 190, 178));
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                string emptyCamText = _canUploadPhoto
                    ? "Khung hình chấm công\n(Đang chờ webcam hoặc chọn ảnh từ máy)"
                    : "Khung hình chấm công\n(Đang chờ webcam...)";
                g.DrawString(emptyCamText, f, br, new RectangleF(10, 10, w - 20, h - 20), sf);
            }

            // Vẽ khung oval nhận diện khuôn mặt ở chính giữa
            int ovalH = (int)(h * 0.72);
            int ovalW = Math.Min((int)(w * 0.54), (int)(ovalH * 0.78));
            var ovalRect = new Rectangle((w - ovalW) / 2, (h - ovalH) / 2, ovalW, ovalH);

            Color guideColor = _isCaptured
                ? CafeTheme.SuccessGreen
                : (_faceDetected ? CafeTheme.SuccessGreen : CafeTheme.CaramelAccent);

            using var guidePen = new Pen(guideColor, _isCaptured ? 3f : 2.4f);
            if (!_isCaptured && !_faceDetected)
                guidePen.DashStyle = DashStyle.Dash;
            g.DrawEllipse(guidePen, ovalRect);

            // Vẽ 4 góc định vị khuôn mặt
            int corner = 18;
            using var cornerPen = new Pen(guideColor, 3f);
            g.DrawLine(cornerPen, ovalRect.Left, ovalRect.Top, ovalRect.Left + corner, ovalRect.Top);
            g.DrawLine(cornerPen, ovalRect.Left, ovalRect.Top, ovalRect.Left, ovalRect.Top + corner);
            g.DrawLine(cornerPen, ovalRect.Right, ovalRect.Top, ovalRect.Right - corner, ovalRect.Top);
            g.DrawLine(cornerPen, ovalRect.Right, ovalRect.Top, ovalRect.Right, ovalRect.Top + corner);
            g.DrawLine(cornerPen, ovalRect.Left, ovalRect.Bottom, ovalRect.Left + corner, ovalRect.Bottom);
            g.DrawLine(cornerPen, ovalRect.Left, ovalRect.Bottom, ovalRect.Left, ovalRect.Bottom - corner);
            g.DrawLine(cornerPen, ovalRect.Right, ovalRect.Bottom, ovalRect.Right - corner, ovalRect.Bottom);
            g.DrawLine(cornerPen, ovalRect.Right, ovalRect.Bottom, ovalRect.Right, ovalRect.Bottom - corner);
        }

        private void CaptureCurrentFrame()
        {
            if (_liveFrame == null)
            {
                lblInlineError.Text = "Chưa có khung hình từ camera để chụp.";
                return;
            }

            _isCaptured = true;
            _photoSource = "Webcam";
            picCamera.Image = null;
            _capturedFrame?.Dispose();
            _capturedFrame = new Bitmap(_liveFrame);
            _capturedBase64 = CompressPhotoToBase64(_capturedFrame);
            picCamera.Image = _capturedFrame;
            picCamera.Invalidate();

            btnCapture.Visible = false;
            btnRetake.Visible = true;
            lblInlineError.Text = string.Empty;
            badgeFaceState.Text = "Đã chụp ảnh — Sẵn sàng xác nhận";
            badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
        }

        private async Task RetakeAsync()
        {
            _isCaptured = false;
            _capturedBase64 = null;
            _photoSource = "Webcam";
            picCamera.Image = null;
            _capturedFrame?.Dispose();
            _capturedFrame = null;

            btnRetake.Visible = false;
            btnCapture.Visible = true;
            lblInlineError.Text = string.Empty;

            if (_cameras.Count == 0)
            {
                btnCapture.Enabled = false;
                badgeFaceState.Text = _canUploadPhoto
                    ? "Không phát hiện webcam — Hãy chọn ảnh từ máy tính"
                    : "Không phát hiện webcam — Vui lòng kết nối webcam để chấm công";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Warning);
                return;
            }

            if (_device == null && cboCamera.SelectedIndex >= 0 && cboCamera.SelectedIndex < _cameras.Count)
                await StartCameraAsync(_cameras[cboCamera.SelectedIndex]);

            if (_isClosing || IsDisposed) return;

            btnCapture.Enabled = _cameras.Count > 0 && _device != null;
            if (_device != null)
            {
                if (_liveFrame != null)
                    picCamera.Image = _liveFrame;
                badgeFaceState.Text = "● Đưa khuôn mặt vào chính giữa khung hình (đủ sáng)";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);
            }
        }

        private void PickPhotoFromFile()
        {
            if (!_canUploadPhoto || AppSession.CurrentUser?.RoleId != 1) return;

            using var ofd = new OpenFileDialog
            {
                Title = "Chọn ảnh khuôn mặt check-in / check-out",
                Filter = "Ảnh khuôn mặt (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                using var loaded = Image.FromFile(ofd.FileName);
                var bmp = new Bitmap(loaded);
                string base64 = CompressPhotoToBase64(bmp);

                _isCaptured = true;
                _photoSource = "Upload";
                picCamera.Image = null;
                _capturedFrame?.Dispose();
                _capturedFrame = bmp;
                _capturedBase64 = base64;
                picCamera.Image = _capturedFrame;
                picCamera.Invalidate();

                btnCapture.Visible = false;
                btnRetake.Visible = true;
                lblInlineError.Text = string.Empty;
                badgeFaceState.Text = "Đã tải ảnh lên thành công — Sẵn sàng xác nhận";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
            }
            catch (Exception ex)
            {
                lblInlineError.Text = $"Không đọc được file ảnh: {ex.Message}";
            }
        }

        private static string CompressPhotoToBase64(Image source)
        {
            const int maxW = 480;
            const int maxH = 360;
            double ratio = Math.Min(1.0, Math.Min(maxW / (double)source.Width, maxH / (double)source.Height));
            int newW = Math.Max(1, (int)Math.Round(source.Width * ratio));
            int newH = Math.Max(1, (int)Math.Round(source.Height * ratio));

            using var resized = new Bitmap(newW, newH);
            using (var g = Graphics.FromImage(resized))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(source, 0, 0, newW, newH);
            }

            using var ms = new MemoryStream();
            var jpegEncoder = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
            if (jpegEncoder != null)
            {
                using var encParams = new EncoderParameters(1);
                encParams.Param[0] = new EncoderParameter(Encoder.Quality, 85L);
                resized.Save(ms, jpegEncoder, encParams);
            }
            else
            {
                resized.Save(ms, ImageFormat.Jpeg);
            }

            return Convert.ToBase64String(ms.ToArray());
        }

        private async Task SubmitShiftAsync()
        {
            // Nếu camera đang chạy mà nhân viên bấm luôn Xác nhận -> tự động chụp khung hình hiện tại cho tiện!
            if (string.IsNullOrEmpty(_capturedBase64) && _liveFrame != null)
            {
                CaptureCurrentFrame();
            }

            if (string.IsNullOrEmpty(_capturedBase64))
            {
                lblInlineError.Text = _canUploadPhoto
                    ? "Vui lòng chụp ảnh khuôn mặt (hoặc chọn ảnh từ máy nếu không có webcam) để xác nhận."
                    : "Vui lòng chụp ảnh khuôn mặt từ webcam để xác nhận.";
                return;
            }

            btnSubmit.Enabled = false;
            btnSubmit.Text = "Đang xác thực khuôn mặt AI...";
            lblInlineError.Text = string.Empty;
            _toolTip.SetToolTip(lblInlineError, string.Empty);
            badgeFaceState.Text = "● Đang phân tích & đối chiếu khuôn mặt AI...";
            badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);

            try
            {
                if (_isAdminEnrollMode)
                {
                    var enrollRes = await ApiService.PostAsync<RegisterFaceRequest, StaffFaceProfileDto>(
                        $"api/admin/staff/{_enrollTargetStaff!.MaNV}/face",
                        new RegisterFaceRequest
                        {
                            AnhKhuonMatBase64 = _capturedBase64,
                            PhotoSource = _photoSource
                        });

                    if (_isClosing || IsDisposed) return;

                    if (!enrollRes.Success || enrollRes.Data == null)
                    {
                        lblInlineError.Text = enrollRes.Message;
                        _toolTip.SetToolTip(lblInlineError, enrollRes.Message);
                        badgeFaceState.Text = "✗ Không đạt kiểm tra khuôn mặt — Bấm 'Chụp lại'";
                        badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Danger);
                        NotificationService.Push("Đăng ký khuôn mặt thất bại", enrollRes.Message, NotificationKind.Warning, "staff");
                        return;
                    }

                    EnrolledFaceProfile = enrollRes.Data;
                    NotificationService.Push("Đã đăng ký khuôn mặt danh tính", enrollRes.Message, NotificationKind.Success, "staff");

                    _isClosing = true;
                    await StopCameraAsync();
                    _cameraStopped = true;
                    if (IsDisposed) return;

                    DialogResult = DialogResult.OK;
                    Close();
                    return;
                }

                ApiResponse<ShiftAttendanceDto> res;
                string? noteText = txtNote != null && !string.IsNullOrWhiteSpace(txtNote.Value) ? txtNote.Value.Trim() : null;
                if (_isCheckOut)
                {
                    res = await ApiService.PostAsync<ShiftCheckOutRequest, ShiftAttendanceDto>("api/shifts/check-out", new ShiftCheckOutRequest
                    {
                        MaChamCong = _shiftState!.ActiveShift?.MaChamCong,
                        AnhKhuonMatBase64 = _capturedBase64,
                        PhotoSource = _photoSource,
                        GhiChu = noteText
                    });
                }
                else
                {
                    int idx = Math.Clamp(cboShift?.SelectedIndex ?? 0, 0, ShiftSchedules.All.Length - 1);
                    string shiftName = ShiftSchedules.All[idx].Name;
                    res = await ApiService.PostAsync<ShiftCheckInRequest, ShiftAttendanceDto>("api/shifts/check-in", new ShiftCheckInRequest
                    {
                        TenCa = shiftName,
                        AnhKhuonMatBase64 = _capturedBase64,
                        PhotoSource = _photoSource,
                        GhiChu = noteText
                    });
                }

                if (_isClosing || IsDisposed) return;

                if (!res.Success || res.Data == null)
                {
                    lblInlineError.Text = res.Message;
                    _toolTip.SetToolTip(lblInlineError, res.Message);
                    badgeFaceState.Text = "✗ Xác thực khuôn mặt không đạt — Bấm 'Chụp lại'";
                    badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Danger);
                    NotificationService.Push(_isCheckOut ? "Chưa thể tan ca" : "Chưa thể vô ca", res.Message, NotificationKind.Warning);
                    return;
                }

                CompletedRecord = res.Data;
                NotificationService.Push(
                    _isCheckOut ? "Đã xác nhận tan ca" : "Đã xác nhận vô ca",
                    res.Message,
                    NotificationKind.Success);

                _isClosing = true;
                await StopCameraAsync();
                _cameraStopped = true;
                if (IsDisposed) return;

                DialogResult = DialogResult.OK;
                Close();
            }
            finally
            {
                if (!_isClosing && !IsDisposed && !btnSubmit.IsDisposed)
                {
                    btnSubmit.Enabled = true;
                    btnSubmit.Text = DefaultSubmitButtonText;
                }
            }
        }

        private async Task StopCameraAsync()
        {
            var dev = _device;
            _device = null;
            await DisposeCaptureDeviceAsync(dev);
        }

        private static async Task DisposeCaptureDeviceAsync(CaptureDevice? dev)
        {
            if (dev == null) return;
            try
            {
                await Task.WhenAny(dev.StopAsync(), Task.Delay(1200));
                dev.Dispose();
            }
            catch { }
        }

        private async void FrmShiftCheckInDialog_FormClosing(object? sender, FormClosingEventArgs e)
        {
            Interlocked.Increment(ref _cameraInitGen);
            if (!_cameraStopped && _device != null)
            {
                DialogResult dr = DialogResult;
                e.Cancel = true;
                if (_isStoppingCamera) return;
                _isStoppingCamera = true;
                _isClosing = true;

                btnCapture.Enabled = false;
                btnSubmit.Enabled = false;
                await StopCameraAsync();
                if (IsDisposed) return;

                _cameraStopped = true;
                picCamera.Image = null;
                _liveFrame?.Dispose();
                _liveFrame = null;
                _capturedFrame?.Dispose();
                _capturedFrame = null;

                if (dr != DialogResult.None)
                    DialogResult = dr;
                if (!IsDisposed && Visible)
                    Close();
                return;
            }

            _isClosing = true;
            _cameraStopped = true;
            picCamera.Image = null;
            _liveFrame?.Dispose();
            _liveFrame = null;
            _capturedFrame?.Dispose();
            _capturedFrame = null;
            _toolTip.Dispose();
        }
    }
}
