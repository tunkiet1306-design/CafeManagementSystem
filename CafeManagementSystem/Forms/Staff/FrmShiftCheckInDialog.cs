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
        private enum DialogMode
        {
            ShiftCheckIn,
            ShiftCheckOut,
            StaffLoginVerify,
            AdminMultiEnroll
        }

        private sealed class QueuedFaceSample : IDisposable
        {
            public Bitmap Thumbnail { get; }
            public string Base64 { get; }
            public string PhotoSource { get; }
            public string Label { get; }

            public QueuedFaceSample(Bitmap thumbnail, string base64, string photoSource, string label)
            {
                Thumbnail = thumbnail;
                Base64 = base64;
                PhotoSource = photoSource;
                Label = label;
            }

            public void Dispose() => Thumbnail.Dispose();
        }

        private const int MaxEnrollSamples = 5;
        private static readonly string[] AngleHints = { "Chính diện", "Nghiêng nhẹ trái", "Nghiêng nhẹ phải", "Ánh sáng khác", "Góc bổ sung" };
        private static readonly Font SubmitFont = new("Segoe UI", 10.0f, FontStyle.Bold);

        private readonly DialogMode _mode;
        private readonly StaffCurrentShiftDto? _shiftState;
        private readonly LoginResponse? _pendingLogin;
        private readonly StaffDto? _enrollTargetStaff;
        private readonly bool _canUploadPhoto;
        private readonly bool _faceVerificationEnabled = true;
        private readonly bool _requireLivenessForWebcam;
        private readonly ToolTip _toolTip = new();

        private ComboBox? cboShift;
        private ComboBox cboCamera = null!;
        private PictureBox picCamera = null!;
        private PillBadge badgeFaceState = null!;
        private Label? lblCameraInfo;
        private Label? lblLivenessPrompt;
        private Label lblInlineError = null!;
        private ModernTextBox? txtNote;
        private RoundedButton btnCapture = null!;
        private RoundedButton btnRetake = null!;
        private RoundedButton btnPickFile = null!;
        private RoundedButton btnSubmit = null!;

        // Điều khiển riêng cho chế độ Quản lý đăng ký đa góc / nhiều ảnh
        private CheckBox? chkReplaceExisting;
        private Label? lblQueueCount;
        private FlowLayoutPanel? flpQueuedSamples;
        private readonly List<QueuedFaceSample> _queuedSamples = new();

        // Active Liveness Detection (chuỗi 3 frame webcam + thử thách cử động ngẫu nhiên)
        private string _livenessChallenge = LivenessChallenges.TurnLeft;
        private readonly List<string> _capturedLivenessFrames = new();
        private volatile bool _isCapturingLiveness;
        private string _livenessOverlayPrompt = string.Empty;
        private int _livenessCapturedStep;

        private List<CaptureDeviceDescriptor> _cameras = new();
        private CaptureDevice? _device;
        private Bitmap? _liveFrame;
        private Bitmap? _bestRecentFrame;
        private double _bestRecentSharpness;
        private long _bestRecentTick;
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
        public LoginResponse? VerifiedLoginResponse { get; private set; }

        /// <summary>
        /// Chế độ Vô ca / Tan ca cho nhân viên đã đăng nhập.
        /// </summary>
        public FrmShiftCheckInDialog(StaffCurrentShiftDto shiftState, bool isCheckOut)
        {
            _shiftState = shiftState;
            _mode = isCheckOut ? DialogMode.ShiftCheckOut : DialogMode.ShiftCheckIn;
            _faceVerificationEnabled = shiftState.FaceVerificationEnabled;
            _requireLivenessForWebcam = shiftState.FaceVerificationEnabled && shiftState.RequireLivenessForWebcam;
            _livenessChallenge = LivenessChallenges.IsValid(shiftState.LivenessChallenge)
                ? LivenessChallenges.Normalize(shiftState.LivenessChallenge)
                : LivenessChallenges.PickRandom();
            _canUploadPhoto = AppSession.CurrentUser?.RoleId == 1 || shiftState.AllowPhotoUploadFallback;
            InitDialog();
        }

        /// <summary>
        /// Chế độ Bước 2 Đăng nhập Nhân viên: Xác thực khuôn mặt AI & tự động mở ca làm việc.
        /// </summary>
        public FrmShiftCheckInDialog(LoginResponse pendingLogin)
        {
            _pendingLogin = pendingLogin;
            _mode = DialogMode.StaffLoginVerify;
            _faceVerificationEnabled = true;
            _requireLivenessForWebcam = pendingLogin.RequireLivenessForWebcam;
            _livenessChallenge = LivenessChallenges.IsValid(pendingLogin.LivenessChallenge)
                ? LivenessChallenges.Normalize(pendingLogin.LivenessChallenge)
                : LivenessChallenges.PickRandom();
            _canUploadPhoto = pendingLogin.RoleId == 1 || pendingLogin.AllowPhotoUploadFallback;
            InitDialog();
        }

        /// <summary>
        /// Chế độ Quản lý đăng ký / bổ sung hồ sơ khuôn mặt đa góc (1-5 ảnh qua webcam hoặc tải từ máy).
        /// </summary>
        public FrmShiftCheckInDialog(StaffDto enrollTargetStaff)
        {
            _enrollTargetStaff = enrollTargetStaff;
            _mode = DialogMode.AdminMultiEnroll;
            _requireLivenessForWebcam = false;
            _canUploadPhoto = true;
            InitDialog();
        }

        private void InitDialog()
        {
            DoubleBuffered = true;
            BuildUI();
            Shown += async (s, e) => await InitializeCamerasAsync();
            FormClosing += FrmShiftCheckInDialog_FormClosing;
        }

        private bool IsCheckOut => _mode == DialogMode.ShiftCheckOut;
        private bool IsLoginMode => _mode == DialogMode.StaffLoginVerify;
        private bool IsAdminEnrollMode => _mode == DialogMode.AdminMultiEnroll;

        private int MaxAllowedNewSamples
        {
            get
            {
                if (!IsAdminEnrollMode || _enrollTargetStaff == null) return 1;
                if (chkReplaceExisting?.Checked == true || !_enrollTargetStaff.HasRegisteredFace)
                    return MaxEnrollSamples;
                return Math.Max(0, MaxEnrollSamples - _enrollTargetStaff.RegisteredFaceCount);
            }
        }

        private string DefaultSubmitButtonText => _mode switch
        {
            DialogMode.StaffLoginVerify => _pendingLogin!.IsFirstTimeAdminEnroll
                ? "KHÓA KHUÔN MẶT & ĐĂNG NHẬP"
                : "XÁC THỰC KHUÔN MẶT & ĐĂNG NHẬP",
            DialogMode.AdminMultiEnroll => (_enrollTargetStaff!.HasRegisteredFace && chkReplaceExisting?.Checked != true)
                ? "LƯU BỔ SUNG ẢNH MẪU AI"
                : "LƯU HỒ SƠ KHUÔN MẶT AI",
            DialogMode.ShiftCheckOut => "XÁC NHẬN TAN CA",
            _ => "XÁC NHẬN VÔ CA"
        };

        private void BuildUI()
        {
            SuspendLayout();

            Text = _mode switch
            {
                DialogMode.StaffLoginVerify => $"Xác thực khuôn mặt đăng nhập ({_pendingLogin!.FullName}) — The UIT Coffee",
                DialogMode.AdminMultiEnroll => $"Đăng ký khuôn mặt đa góc AI ({_enrollTargetStaff!.HoTen}) — The UIT Coffee",
                DialogMode.ShiftCheckOut => "Xác nhận tan ca (Xác thực khuôn mặt AI) — The UIT Coffee",
                _ => "Xác nhận vô ca (Xác thực khuôn mặt AI) — The UIT Coffee"
            };

            ClientSize = new Size(820, 640);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // Header
            var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = CafeTheme.EspressoDark };
            string headerTitle = _mode switch
            {
                DialogMode.StaffLoginVerify => "BƯỚC 2: XÁC THỰC KHUÔN MẶT ĐĂNG NHẬP & TỰ ĐỘNG VÔ CA",
                DialogMode.AdminMultiEnroll => "ĐĂNG KÝ KHUÔN MẶT DANH TÍNH ĐA GÓC (1 TÀI KHOẢN = 1 NGƯỜI)",
                DialogMode.ShiftCheckOut => "XÁC NHẬN TAN CA — XÁC THỰC KHUÔN MẶT AI",
                _ => "XÁC NHẬN VÔ CA — XÁC THỰC KHUÔN MẶT AI"
            };

            string headerSub = _mode switch
            {
                DialogMode.StaffLoginVerify =>
                    $"{_pendingLogin!.FullName} ({_pendingLogin.RoleName})  •  Đơn giá: {_pendingLogin.LuongTheoGio:N0} đ/giờ  •  {DateTime.Now:HH:mm dd/MM/yyyy}",
                DialogMode.AdminMultiEnroll =>
                    $"Nhân viên: {_enrollTargetStaff!.HoTen} ({_enrollTargetStaff.Username})  •  {_enrollTargetStaff.ChucVu}  •  Quét webcam hoặc chọn 1–{MaxEnrollSamples} ảnh",
                _ =>
                    $"{AppSession.CurrentUser!.FullName} ({AppSession.CurrentUser.RoleName})  •  Đơn giá: {_shiftState!.LuongTheoGio:N0} đ/giờ  •  {DateTime.Now:HH:mm dd/MM/yyyy}"
            };

            header.Controls.Add(new Label
            {
                Text = headerTitle,
                Font = CafeTheme.FontHeading(12.8f),
                ForeColor = Color.White,
                Location = new Point(22, 11),
                AutoSize = true,
                UseMnemonic = false
            });
            header.Controls.Add(new Label
            {
                Text = headerSub,
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(22, 41),
                Size = new Size(776, 20),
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
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57f));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43f));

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
                Size = new Size(330, 28),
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
                Font = CafeTheme.FontBodyBold(8.5f)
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
                Text = IsAdminEnrollMode
                    ? "Chụp thêm góc mặt"
                    : (_requireLivenessForWebcam ? "Quét Liveness (3 bước)" : "Chụp khuôn mặt"),
                Size = new Size(IsAdminEnrollMode ? 168 : (_requireLivenessForWebcam ? 176 : 154), 40),
                Margin = new Padding(0, 0, 8, 0),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(9.0f),
                Enabled = false
            };
            btnCapture.Click += async (s, e) =>
            {
                if (!IsAdminEnrollMode && _requireLivenessForWebcam)
                    await CaptureLivenessSequenceAsync();
                else
                    CaptureCurrentFrame();
            };

            btnRetake = new RoundedButton
            {
                Text = "Chụp lại",
                Size = new Size(112, 40),
                Margin = new Padding(0, 0, 8, 0),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                Font = CafeTheme.FontBodyBold(9f),
                Visible = false
            };
            btnRetake.Click += async (s, e) => await RetakeAsync();

            btnPickFile = new RoundedButton
            {
                Text = IsAdminEnrollMode ? "Chọn ảnh từ máy (1–5)" : "Chọn ảnh từ máy",
                Size = new Size(IsAdminEnrollMode ? 174 : 146, 40),
                Margin = new Padding(0),
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.BorderNormal,
                ForeColor = CafeTheme.EspressoDark,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Font = CafeTheme.FontBodyBold(8.5f),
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

            // RIGHT: Context Details & Confirm Action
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
            int cardW = 292;
            string rightHeading = _mode switch
            {
                DialogMode.StaffLoginVerify => "XÁC THỰC ĐĂNG NHẬP & VÔ CA",
                DialogMode.AdminMultiEnroll => "HỒ SƠ KHUÔN MẶT ĐA GÓC AI",
                DialogMode.ShiftCheckOut => "THÔNG TIN TAN CA",
                _ => "THÔNG TIN CA LÀM VIỆC"
            };

            pnlInfoScroll.Controls.Add(new Label
            {
                Text = rightHeading,
                Font = CafeTheme.FontSubHeading(10.3f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, y),
                AutoSize = true
            });
            y += 28;

            if (IsAdminEnrollMode)
            {
                BuildAdminEnrollRightPanel(pnlInfoScroll, cardW, ref y);
            }
            else if (IsLoginMode)
            {
                BuildStaffLoginRightPanel(pnlInfoScroll, cardW, ref y);
            }
            else
            {
                BuildShiftRightPanel(pnlInfoScroll, cardW, ref y);
            }

            var pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 128,
                Padding = new Padding(16, 4, 16, 14),
                BackColor = Color.Transparent
            };

            lblInlineError = new Label
            {
                Text = string.Empty,
                Font = CafeTheme.FontSmall(8.3f),
                ForeColor = CafeTheme.DangerRed,
                Dock = DockStyle.Top,
                Height = 60,
                AutoEllipsis = true,
                UseMnemonic = false
            };

            btnSubmit = new RoundedButton
            {
                Text = DefaultSubmitButtonText,
                Dock = DockStyle.Bottom,
                Height = 46,
                NormalColor = _mode switch
                {
                    DialogMode.AdminMultiEnroll => CafeTheme.CoffeePrimary,
                    DialogMode.ShiftCheckOut => CafeTheme.WarningAmber,
                    _ => CafeTheme.SuccessGreen
                },
                HoverColor = _mode switch
                {
                    DialogMode.AdminMultiEnroll => CafeTheme.CoffeeHover,
                    DialogMode.ShiftCheckOut => Color.FromArgb(185, 108, 32),
                    _ => CafeTheme.SuccessHover
                },
                Font = SubmitFont
            };
            btnSubmit.Click += async (s, e) => await SubmitActionAsync();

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

        private void BuildAdminEnrollRightPanel(Panel host, int cardW, ref int y)
        {
            var target = _enrollTargetStaff!;
            var staffBox = new RoundedPanel
            {
                Location = new Point(16, y),
                Size = new Size(cardW, 88),
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal
            };
            staffBox.Controls.Add(new Label
            {
                Text = $"{target.HoTen} (#{target.MaNV})",
                Font = CafeTheme.FontBodyBold(9.6f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(12, 9),
                Size = new Size(cardW - 24, 20),
                UseMnemonic = false
            });
            staffBox.Controls.Add(new Label
            {
                Text = $"Tài khoản: {target.Username}  •  {target.ChucVu}",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(12, 33),
                Size = new Size(cardW - 24, 18),
                UseMnemonic = false
            });
            staffBox.Controls.Add(new Label
            {
                Text = target.HasRegisteredFace
                    ? $"Hiện đã có: {Math.Max(1, target.RegisteredFaceCount)}/{MaxEnrollSamples} ảnh mẫu ({target.FaceRegisteredAt:dd/MM/yyyy})"
                    : "Hiện chưa có ảnh mẫu (cần tối thiểu 1 ảnh để đăng nhập)",
                Font = CafeTheme.FontSmall(8.2f),
                ForeColor = target.HasRegisteredFace ? CafeTheme.SuccessGreen : CafeTheme.WarningAmber,
                Location = new Point(12, 56),
                Size = new Size(cardW - 24, 20),
                UseMnemonic = false
            });
            host.Controls.Add(staffBox);
            y += 96;

            if (target.HasRegisteredFace)
            {
                chkReplaceExisting = new CheckBox
                {
                    Text = "Thay thế toàn bộ hồ sơ mặt cũ (bỏ tích để bổ sung góc)",
                    Location = new Point(16, y),
                    Size = new Size(cardW, 34),
                    Font = CafeTheme.FontSmall(8.3f),
                    ForeColor = CafeTheme.TextPrimary,
                    Checked = target.RegisteredFaceCount >= MaxEnrollSamples
                };
                chkReplaceExisting.CheckedChanged += (s, e) =>
                {
                    btnSubmit.Text = DefaultSubmitButtonText;
                    RefreshQueuedSamplesUi();
                };
                host.Controls.Add(chkReplaceExisting);
                y += 38;
            }

            // Dải ảnh mẫu chuẩn bị lưu (1-5 ảnh)
            lblQueueCount = new Label
            {
                Text = $"Ảnh chuẩn bị lưu: 0/{MaxAllowedNewSamples} (khuyên dùng 2–3 góc/ảnh)",
                Font = CafeTheme.FontBodyBold(8.6f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, y),
                Size = new Size(cardW, 20),
                UseMnemonic = false
            };
            host.Controls.Add(lblQueueCount);
            y += 24;

            var queueCard = new RoundedPanel
            {
                Location = new Point(16, y),
                Size = new Size(cardW, 92),
                BorderRadius = 10,
                FillColor = CafeTheme.SoftInputBg,
                BorderColor = CafeTheme.BorderNormal,
                Padding = new Padding(6)
            };
            flpQueuedSamples = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.Transparent
            };
            queueCard.Controls.Add(flpQueuedSamples);
            host.Controls.Add(queueCard);
            y += 100;

            var ruleBox = new RoundedPanel
            {
                Location = new Point(16, y),
                Size = new Size(cardW, 134),
                BorderRadius = 10,
                FillColor = CafeTheme.SoftInfoBg,
                BorderColor = CafeTheme.SoftInfoBorder
            };
            ruleBox.Controls.Add(new Label
            {
                Text = "AI Dual-View TTA (đa góc & khử màu/nền):",
                Font = CafeTheme.FontBodyBold(8.5f),
                ForeColor = CafeTheme.SoftInfoText,
                Location = new Point(10, 8),
                AutoSize = true
            });
            ruleBox.Controls.Add(new Label
            {
                Text = "• Có nhân viên tại quán: bấm 'Chụp thêm góc mặt' 2–3 lần (chính diện + nghiêng nhẹ trái/phải).\n" +
                       "• Không có nhân viên ở đây: bấm 'Chọn ảnh từ máy (1–5)' để tải ảnh chân dung chụp ở nhiều góc/ánh sáng.\n" +
                       "• AI tự kiểm tra tất cả ảnh đều là CÙNG 1 NGƯỜI và không trùng nhân viên khác.",
                Font = CafeTheme.FontSmall(8.0f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(10, 28),
                Size = new Size(cardW - 20, 98),
                UseMnemonic = false
            });
            host.Controls.Add(ruleBox);
            y += 142;

            RefreshQueuedSamplesUi();
        }

        private void BuildStaffLoginRightPanel(Panel host, int cardW, ref int y)
        {
            var pending = _pendingLogin!;
            bool firstAdmin = pending.IsFirstTimeAdminEnroll;

            var identityBox = new RoundedPanel
            {
                Location = new Point(16, y),
                Size = new Size(cardW, 86),
                BorderRadius = 10,
                FillColor = firstAdmin ? CafeTheme.SoftWarningBg : CafeTheme.SoftSuccessBg,
                BorderColor = firstAdmin ? CafeTheme.SoftWarningBorder : CafeTheme.SoftSuccessBorder
            };
            identityBox.Controls.Add(new Label
            {
                Text = firstAdmin
                    ? "⚠ Khởi tạo khuôn mặt Quản lý lần đầu"
                    : "✓ Bảo mật 2 lớp — Xác thực khuôn mặt AI",
                Font = CafeTheme.FontBodyBold(8.8f),
                ForeColor = firstAdmin ? CafeTheme.SoftWarningText : CafeTheme.SoftSuccessText,
                Location = new Point(10, 8),
                Size = new Size(cardW - 20, 20),
                UseMnemonic = false
            });
            identityBox.Controls.Add(new Label
            {
                Text = firstAdmin
                    ? "Tài khoản Quản lý chưa có khuôn mặt mẫu. Ảnh hợp lệ lần này sẽ được khóa cố định làm danh tính gốc và đăng nhập."
                    : $"Nhìn thẳng vào camera để AI đối chiếu danh tính '{pending.FullName}'. Khớp khuôn mặt mới cho phép đăng nhập & tự động vô ca!",
                Font = CafeTheme.FontSmall(8.1f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(10, 30),
                Size = new Size(cardW - 20, 48),
                UseMnemonic = false
            });
            host.Controls.Add(identityBox);
            y += 96;

            if (pending.IsAlreadyInShift && pending.ActiveShift != null)
            {
                var active = pending.ActiveShift;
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
                    Text = $"Đang trong {active.TenCa} ({active.GioBatDauCa} - {active.GioKetThucCa})",
                    Font = CafeTheme.FontBodyBold(9.3f),
                    ForeColor = CafeTheme.SuccessGreen,
                    Location = new Point(12, 10),
                    Size = new Size(cardW - 24, 22),
                    UseMnemonic = false
                });
                activeBox.Controls.Add(new Label
                {
                    Text = $"Bạn đã vô ca lúc {active.ThoiGianCheckIn:HH:mm} ({active.TrangThaiCheckIn}). Xác thực khuôn mặt xong sẽ tiếp tục ca hiện tại.",
                    Font = CafeTheme.FontSmall(8.3f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(12, 36),
                    Size = new Size(cardW - 24, 42),
                    UseMnemonic = false
                });
                host.Controls.Add(activeBox);
                y += 96;
            }
            else
            {
                host.Controls.Add(new Label
                {
                    Text = "Ca làm tự động Check-in sau khi đăng nhập:",
                    Font = CafeTheme.FontBodyBold(9.0f),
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
                    Font = CafeTheme.FontBody(9.5f)
                };
                foreach (var def in ShiftSchedules.All)
                    cboShift.Items.Add(def.DisplayLabel);

                int defaultIdx = Array.FindIndex(ShiftSchedules.All, d =>
                    d.Name.Equals(pending.SuggestedShiftName, StringComparison.OrdinalIgnoreCase));
                cboShift.SelectedIndex = defaultIdx >= 0 ? defaultIdx : 0;
                host.Controls.Add(cboShift);
                y += 42;
            }

            if (_requireLivenessForWebcam)
            {
                AddLivenessChallengeBox(host, cardW, ref y);
            }

            var autoShiftInfo = new RoundedPanel
            {
                Location = new Point(16, y),
                Size = new Size(cardW, 114),
                BorderRadius = 10,
                FillColor = CafeTheme.SoftInfoBg,
                BorderColor = CafeTheme.SoftInfoBorder
            };
            autoShiftInfo.Controls.Add(new Label
            {
                Text = "Tự động ghi nhận vào ca & chống chấm công hộ:",
                Font = CafeTheme.FontBodyBold(8.6f),
                ForeColor = CafeTheme.SoftInfoText,
                Location = new Point(10, 8),
                AutoSize = true
            });
            autoShiftInfo.Controls.Add(new Label
            {
                Text = "• Hệ thống tự chọn khung hình sắc nét nhất và chuẩn hóa ánh sáng/màu sắc bằng AI.\n" +
                       "• Ngay khi khớp danh tính, hệ thống cấp phiên làm việc và tự động mở ca làm (tính lương theo giờ thực tế).\n" +
                       "• Chỉ để duy nhất 1 người (chính chủ) trước camera.",
                Font = CafeTheme.FontSmall(8.0f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(10, 29),
                Size = new Size(cardW - 20, 78),
                UseMnemonic = false
            });
            host.Controls.Add(autoShiftInfo);
            y += 122;
        }

        private void BuildShiftRightPanel(Panel host, int cardW, ref int y)
        {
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
            host.Controls.Add(identityBox);
            y += 82;

            if (!IsCheckOut)
            {
                host.Controls.Add(new Label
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
                host.Controls.Add(cboShift);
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
                host.Controls.Add(activeBox);
                y += 94;
            }

            if (_requireLivenessForWebcam)
            {
                AddLivenessChallengeBox(host, cardW, ref y);
            }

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
            host.Controls.Add(noteBox);
            y += 92;

            host.Controls.Add(new Label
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
            host.Controls.Add(txtNote);
            y += 62;

            lblCameraInfo = new Label
            {
                Text = $"Tháng này: {_shiftState.ShiftsThisMonth} ca • Dự tính {_shiftState.EstimatedSalaryThisMonth:N0} đ",
                Font = CafeTheme.FontSmall(8.3f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(16, y),
                Size = new Size(cardW, 22)
            };
            host.Controls.Add(lblCameraInfo);
        }

        private void AddLivenessChallengeBox(Panel host, int cardW, ref int y)
        {
            var livenessBox = new RoundedPanel
            {
                Location = new Point(16, y),
                Size = new Size(cardW, 86),
                BorderRadius = 10,
                FillColor = CafeTheme.SoftWarningBg,
                BorderColor = CafeTheme.SoftWarningBorder
            };
            livenessBox.Controls.Add(new Label
            {
                Text = "🛡 Chống giả mạo ảnh tĩnh (Active Liveness):",
                Font = CafeTheme.FontBodyBold(8.5f),
                ForeColor = CafeTheme.SoftWarningText,
                Location = new Point(10, 7),
                Size = new Size(cardW - 20, 18),
                UseMnemonic = false
            });
            lblLivenessPrompt = new Label
            {
                Text = BuildLivenessBoxInstructionText(),
                Font = CafeTheme.FontSmall(8.1f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(10, 27),
                Size = new Size(cardW - 20, 52),
                UseMnemonic = false
            };
            livenessBox.Controls.Add(lblLivenessPrompt);
            host.Controls.Add(livenessBox);
            y += 94;
        }

        private string BuildLivenessBoxInstructionText()
        {
            string arrow = LivenessChallenges.GetDirectionArrow(_livenessChallenge);
            string instr = LivenessChallenges.GetInstruction(_livenessChallenge);
            return $"{arrow} Thử thách: {instr}\n• Nhìn thẳng → bấm 'Quét Liveness (3 bước)' rồi thực hiện cử động trong ~2 giây (chặn ảnh in/màn hình).";
        }

        private void RefreshQueuedSamplesUi()
        {
            if (!IsAdminEnrollMode || flpQueuedSamples == null || lblQueueCount == null) return;

            int maxAdd = MaxAllowedNewSamples;
            lblQueueCount.Text = maxAdd == 0
                ? $"Đã đủ {MaxEnrollSamples}/{MaxEnrollSamples} ảnh — Tích 'Thay thế toàn bộ' để cập nhật"
                : $"Ảnh chuẩn bị lưu: {_queuedSamples.Count}/{maxAdd} (bấm ảnh để gỡ)";

            flpQueuedSamples.SuspendLayout();
            try
            {
                while (flpQueuedSamples.Controls.Count > 0)
                {
                    var ctrl = flpQueuedSamples.Controls[0];
                    flpQueuedSamples.Controls.RemoveAt(0);
                    if (ctrl is PictureBox pb) pb.Image = null;
                    ctrl.Dispose();
                }

                if (_queuedSamples.Count == 0)
                {
                    flpQueuedSamples.Controls.Add(new Label
                    {
                        Text = "Chưa có ảnh nào được chọn.\nChụp bằng webcam bên trái hoặc bấm 'Chọn ảnh từ máy (1–5)'.",
                        Font = CafeTheme.FontSmall(8.0f),
                        ForeColor = CafeTheme.TextSecondary,
                        Size = new Size(264, 68),
                        TextAlign = ContentAlignment.MiddleCenter
                    });
                }
                else
                {
                    for (int i = 0; i < _queuedSamples.Count; i++)
                    {
                        var sample = _queuedSamples[i];
                        int idx = i;
                        var pb = new PictureBox
                        {
                            Size = new Size(64, 72),
                            Margin = new Padding(0, 0, 6, 0),
                            Image = sample.Thumbnail,
                            SizeMode = PictureBoxSizeMode.Zoom,
                            BackColor = Color.White,
                            BorderStyle = BorderStyle.FixedSingle,
                            Cursor = Cursors.Hand
                        };
                        _toolTip.SetToolTip(pb, $"{sample.Label} ({sample.PhotoSource}) — Bấm để xóa khỏi danh sách");
                        pb.Click += (s, e) =>
                        {
                            if (idx >= 0 && idx < _queuedSamples.Count)
                            {
                                var removed = _queuedSamples[idx];
                                _queuedSamples.RemoveAt(idx);
                                removed.Dispose();
                                RefreshQueuedSamplesUi();
                            }
                        };
                        flpQueuedSamples.Controls.Add(pb);
                    }
                }
            }
            finally
            {
                flpQueuedSamples.ResumeLayout();
            }

            if (btnCapture != null && !btnCapture.IsDisposed && _device != null)
            {
                string nextHint = AngleHints[Math.Min(_queuedSamples.Count, AngleHints.Length - 1)];
                btnCapture.Text = _queuedSamples.Count < maxAdd
                    ? $"Chụp ({nextHint})"
                    : $"Đã đủ {_queuedSamples.Count}/{maxAdd} ảnh";
                btnCapture.Enabled = _queuedSamples.Count < maxAdd;
            }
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
                        ? "Không phát hiện webcam — Hãy chọn ảnh chân dung từ máy tính"
                        : "Không phát hiện webcam — Vui lòng kết nối webcam để xác thực";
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

                btnCapture.Enabled = !IsAdminEnrollMode || _queuedSamples.Count < MaxAllowedNewSamples;
                badgeFaceState.Text = IsAdminEnrollMode
                    ? "● Đưa nhân viên vào giữa khung oval — Chụp 2–3 góc hoặc chọn ảnh từ máy"
                    : "● Đưa duy nhất khuôn mặt của bạn vào giữa khung oval (đủ sáng)";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);
                if (IsAdminEnrollMode) RefreshQueuedSamplesUi();
            }
            catch (Exception ex)
            {
                await DisposeCaptureDeviceAsync(opened);
                _device = null;

                if (_isClosing || IsDisposed || gen != _cameraInitGen) return;
                btnCapture.Enabled = false;
                badgeFaceState.Text = _canUploadPhoto
                    ? "Camera đang bận — Có thể chọn ảnh chân dung từ máy"
                    : "Camera đang bận — Vui lòng đóng ứng dụng khác đang dùng webcam";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Warning);
                lblInlineError.Text = $"Không khởi động được camera: {ex.Message}";
            }
        }

        private void OnFrameArrived(PixelBufferScope bufferScope)
        {
            if (_isClosing || (_isCaptured && !IsAdminEnrollMode)) return;

            long nowTick = Environment.TickCount64;
            if (nowTick - Interlocked.Read(ref _lastFrameTick) < 220) return;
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

                var (hasFace, sharpness) = AnalyzeFrameQualityInOval(frame);

                if (_isClosing || (_isCaptured && !IsAdminEnrollMode) || !IsHandleCreated || IsDisposed)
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
                            if (_isClosing || (_isCaptured && !IsAdminEnrollMode) || !IsHandleCreated || IsDisposed)
                            {
                                capturedForUi.Dispose();
                                return;
                            }

                            var old = _liveFrame;
                            _liveFrame = capturedForUi;
                            picCamera.Image = _liveFrame;
                            old?.Dispose();

                            // Giữ lại khung hình sắc nét nhất trong cửa sổ 1.2 giây gần nhất để tự tránh nhòe rung tay/nháy mắt
                            long curTick = Environment.TickCount64;
                            if (hasFace && (_bestRecentFrame == null || (curTick - _bestRecentTick) > 1200 || sharpness >= _bestRecentSharpness))
                            {
                                var oldBest = _bestRecentFrame;
                                _bestRecentFrame = new Bitmap(_liveFrame);
                                _bestRecentSharpness = sharpness;
                                _bestRecentTick = curTick;
                                oldBest?.Dispose();
                            }

                            if (_faceDetected != hasFace)
                            {
                                _faceDetected = hasFace;
                                badgeFaceState.Text = hasFace
                                    ? (IsAdminEnrollMode
                                        ? "Khung hình rõ nét — Bấm 'Chụp' để thêm góc mặt"
                                        : "Khung hình đủ sáng & rõ — Bấm 'Chụp' hoặc 'Xác thực'")
                                    : "● Đưa duy nhất khuôn mặt vào chính giữa khung oval (đủ sáng)";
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
        /// Phân tích nhanh ánh sáng, tương phản và độ sắc nét biên cạnh trong khung oval bằng LockBits (24bpp BGR).
        /// </summary>
        private static (bool Ready, double Sharpness) AnalyzeFrameQualityInOval(Bitmap bmp)
        {
            BitmapData? data = null;
            try
            {
                int w = bmp.Width;
                int h = bmp.Height;
                if (w < 60 || h < 60) return (false, 0.0);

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
                double sumY = 0, sumY2 = 0, edgeSum = 0;

                for (int py = y0; py < y1 - stepY; py += stepY)
                {
                    int rowOffset = py * absStride;
                    int nextRowOffset = (py + stepY) * absStride;
                    for (int px = x0; px < x1 - stepX; px += stepX)
                    {
                        int idx = rowOffset + px * 3;
                        byte b = buffer[idx];
                        byte g = buffer[idx + 1];
                        byte r = buffer[idx + 2];

                        double yVal = 0.299 * r + 0.587 * g + 0.114 * b;
                        double cb = 128 - 0.168736 * r - 0.331264 * g + 0.5 * b;
                        double cr = 128 + 0.5 * r - 0.418688 * g - 0.081312 * b;

                        int idxR = rowOffset + (px + stepX) * 3;
                        int idxD = nextRowOffset + px * 3;
                        double yRight = 0.299 * buffer[idxR + 2] + 0.587 * buffer[idxR + 1] + 0.114 * buffer[idxR];
                        double yDown = 0.299 * buffer[idxD + 2] + 0.587 * buffer[idxD + 1] + 0.114 * buffer[idxD];
                        edgeSum += Math.Abs(yVal - yRight) + Math.Abs(yVal - yDown);

                        totalSamples++;
                        sumY += yVal;
                        sumY2 += yVal * yVal;

                        if (yVal > 40 && cb >= 74 && cb <= 132 && cr >= 128 && cr <= 180)
                            skinSamples++;
                    }
                }

                if (totalSamples == 0) return (false, 0.0);
                double meanY = sumY / totalSamples;
                double variance = (sumY2 / totalSamples) - (meanY * meanY);
                double skinRatio = skinSamples / (double)totalSamples;
                double sharpness = edgeSum / totalSamples;

                return (skinRatio >= 0.07 && variance >= 110.0, sharpness);
            }
            catch
            {
                return (false, 0.0);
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
                    ? "Khung hình nhận diện khuôn mặt AI\n(Đang chờ webcam hoặc chọn ảnh từ máy)"
                    : "Khung hình nhận diện khuôn mặt AI\n(Đang chờ webcam...)";
                g.DrawString(emptyCamText, f, br, new RectangleF(10, 10, w - 20, h - 20), sf);
            }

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

            // Vẽ thanh hướng dẫn thử thách Active Liveness & chỉ báo 3 bước ngay trên khung webcam
            if (_requireLivenessForWebcam && !IsAdminEnrollMode && _photoSource == "Webcam" && (!_isCaptured || _isCapturingLiveness))
            {
                string arrow = LivenessChallenges.GetDirectionArrow(_livenessChallenge);
                string instr = LivenessChallenges.GetInstruction(_livenessChallenge);
                string bannerText = !string.IsNullOrWhiteSpace(_livenessOverlayPrompt)
                    ? _livenessOverlayPrompt
                    : $"{arrow} Thử thách Liveness: {instr}";

                var bannerRect = new Rectangle(12, 10, Math.Max(120, w - 24), 32);
                using var bannerPath = CafeTheme.CreateRoundedPath(bannerRect, 10);
                Color bannerBg = _isCapturingLiveness
                    ? Color.FromArgb(220, 180, 92, 18)
                    : Color.FromArgb(195, 34, 24, 18);
                using var bannerBrush = new SolidBrush(bannerBg);
                g.FillPath(bannerBrush, bannerPath);

                using var bannerFont = CafeTheme.FontBodyBold(8.8f);
                TextRenderer.DrawText(
                    g,
                    bannerText,
                    bannerFont,
                    bannerRect,
                    Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                // 3 chấm tiến độ thu khung hình Liveness (1: Chính diện, 2: Đang cử động, 3: Hoàn tất)
                int dotSize = 10;
                int dotGap = 14;
                int totalDotW = (dotSize * 3) + (dotGap * 2);
                int startX = (w - totalDotW) / 2;
                int dotY = h - 22;
                for (int step = 1; step <= 3; step++)
                {
                    Color dotColor = step <= _livenessCapturedStep
                        ? CafeTheme.SuccessGreen
                        : (_isCapturingLiveness && step == _livenessCapturedStep + 1
                            ? CafeTheme.CaramelAccent
                            : Color.FromArgb(150, 220, 210, 200));
                    using var dotBr = new SolidBrush(dotColor);
                    g.FillEllipse(dotBr, startX + (step - 1) * (dotSize + dotGap), dotY, dotSize, dotSize);
                }
            }
        }

        private Bitmap? PickSharpestLiveFrameCopy()
        {
            long now = Environment.TickCount64;
            if (_bestRecentFrame != null && (now - _bestRecentTick) <= 1300)
                return new Bitmap(_bestRecentFrame);
            if (_liveFrame != null)
                return new Bitmap(_liveFrame);
            return null;
        }

        private Bitmap? CopyCurrentLiveFrameOnly()
        {
            if (_liveFrame != null)
                return new Bitmap(_liveFrame);
            return null;
        }

        private async Task<bool> WaitCaptureIntervalAsync(int totalMs)
        {
            int elapsed = 0;
            while (elapsed < totalMs)
            {
                if (_isClosing || IsDisposed) return false;
                int step = Math.Min(100, totalMs - elapsed);
                await Task.Delay(step);
                elapsed += step;
            }
            return !_isClosing && !IsDisposed;
        }

        /// <summary>
        /// Chụp chuỗi 3 khung hình Active Liveness liên tiếp từ FlashCap webcam:
        /// Frame 1: Chính diện -> Frame 2 (~1.1s): Đang cử động -> Frame 3 (~2.0s): Hoàn tất cử động theo thử thách.
        /// </summary>
        private async Task<bool> CaptureLivenessSequenceAsync()
        {
            if (_isCapturingLiveness) return false;

            using var frame1 = PickSharpestLiveFrameCopy();
            if (frame1 == null)
            {
                lblInlineError.Text = "Chưa có khung hình từ camera để quét Active Liveness.";
                return false;
            }

            _isCapturingLiveness = true;
            _capturedLivenessFrames.Clear();
            _livenessCapturedStep = 0;
            _photoSource = "Webcam";
            lblInlineError.Text = string.Empty;
            btnCapture.Enabled = false;
            btnSubmit.Enabled = false;
            if (btnPickFile != null) btnPickFile.Enabled = false;

            string arrow = LivenessChallenges.GetDirectionArrow(_livenessChallenge);
            string instr = LivenessChallenges.GetInstruction(_livenessChallenge);

            try
            {
                // Frame 1: Chính diện
                string f1Base64 = CompressPhotoToBase64(frame1, maxW: 640, maxH: 480, quality: 86L);
                _capturedLivenessFrames.Add(f1Base64);
                _capturedFrame?.Dispose();
                _capturedFrame = new Bitmap(frame1);
                _capturedBase64 = f1Base64;
                _livenessCapturedStep = 1;

                _livenessOverlayPrompt = $"{arrow} Bước 1/3 OK! Hãy {instr} ngay...";
                badgeFaceState.Text = $"● Bước 1/3 xong — Hãy {instr} ngay trong 1 giây!";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Warning);
                if (lblLivenessPrompt != null)
                    lblLivenessPrompt.Text = $"{arrow} Đang quét (1/3): Đã chụp chính diện — Hãy {instr} ngay!";
                picCamera.Invalidate();

                if (!await WaitCaptureIntervalAsync(1100))
                    return false;

                // Frame 2: Đang thực hiện cử động (lấy trực tiếp _liveFrame mới nhất, KHÔNG dùng _bestRecentFrame cũ)
                using (var frame2 = CopyCurrentLiveFrameOnly())
                {
                    if (frame2 != null)
                    {
                        _capturedLivenessFrames.Add(CompressPhotoToBase64(frame2, maxW: 640, maxH: 480, quality: 84L));
                        _livenessCapturedStep = 2;
                    }
                }

                _livenessOverlayPrompt = $"{arrow} Bước 2/3 OK! Giữ tư thế {instr}...";
                badgeFaceState.Text = "● Bước 2/3 xong — Giữ thêm 1 giây để chốt 5 điểm landmark...";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);
                if (lblLivenessPrompt != null)
                    lblLivenessPrompt.Text = $"{arrow} Đang quét (2/3): Giữ tư thế {instr}...";
                picCamera.Invalidate();

                if (!await WaitCaptureIntervalAsync(900))
                    return false;

                // Frame 3: Hoàn tất cử động
                using (var frame3 = CopyCurrentLiveFrameOnly())
                {
                    if (frame3 != null)
                    {
                        _capturedLivenessFrames.Add(CompressPhotoToBase64(frame3, maxW: 640, maxH: 480, quality: 84L));
                        _livenessCapturedStep = 3;
                    }
                }

                if (_capturedLivenessFrames.Count < 2)
                {
                    lblInlineError.Text = "Camera không trả về đủ khung hình liên tiếp. Vui lòng thử lại.";
                    return false;
                }

                _isCaptured = true;
                _livenessOverlayPrompt = string.Empty;
                picCamera.Image = _capturedFrame;
                picCamera.Invalidate();

                btnCapture.Visible = false;
                btnRetake.Visible = true;
                badgeFaceState.Text = $"✓ Đã thu {_capturedLivenessFrames.Count}/3 khung hình Active Liveness — Sẵn sàng xác thực AI";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
                if (lblLivenessPrompt != null)
                    lblLivenessPrompt.Text = $"✓ Đã thu {_capturedLivenessFrames.Count}/3 khung hình ({instr}). Bấm nút xác nhận bên dưới để gửi AI kiểm chứng!";

                return true;
            }
            finally
            {
                _isCapturingLiveness = false;
                if (!_isClosing && !IsDisposed)
                {
                    if (!btnCapture.IsDisposed) btnCapture.Enabled = _cameras.Count > 0 && _device != null;
                    if (!btnSubmit.IsDisposed) btnSubmit.Enabled = true;
                    if (btnPickFile != null && !btnPickFile.IsDisposed) btnPickFile.Enabled = _canUploadPhoto;
                    picCamera.Invalidate();
                }
            }
        }

        private void CaptureCurrentFrame()
        {
            using var chosen = PickSharpestLiveFrameCopy();
            if (chosen == null)
            {
                lblInlineError.Text = "Chưa có khung hình từ camera để chụp.";
                return;
            }

            if (IsAdminEnrollMode)
            {
                int maxAdd = MaxAllowedNewSamples;
                if (_queuedSamples.Count >= maxAdd)
                {
                    lblInlineError.Text = maxAdd == 0
                        ? $"Nhân viên đã đủ {MaxEnrollSamples}/{MaxEnrollSamples} ảnh mẫu. Hãy tích 'Thay thế toàn bộ' để đăng ký lại."
                        : $"Đã đạt tối đa {maxAdd} ảnh mẫu chuẩn bị lưu.";
                    return;
                }

                string base64 = CompressPhotoToBase64(chosen, maxW: 640, maxH: 480, quality: 88L);
                string label = AngleHints[Math.Min(_queuedSamples.Count, AngleHints.Length - 1)];
                _queuedSamples.Add(new QueuedFaceSample(CreateThumbnail(chosen), base64, "Webcam", label));
                lblInlineError.Text = string.Empty;
                badgeFaceState.Text = $"✓ Đã chụp góc '{label}' ({_queuedSamples.Count}/{maxAdd}) — Có thể chụp thêm góc khác hoặc Lưu";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
                RefreshQueuedSamplesUi();
                return;
            }

            _isCaptured = true;
            _photoSource = "Webcam";
            picCamera.Image = null;
            _capturedFrame?.Dispose();
            _capturedFrame = new Bitmap(chosen);
            _capturedBase64 = CompressPhotoToBase64(_capturedFrame, maxW: 640, maxH: 480, quality: 88L);
            picCamera.Image = _capturedFrame;
            picCamera.Invalidate();

            btnCapture.Visible = false;
            btnRetake.Visible = true;
            lblInlineError.Text = string.Empty;
            badgeFaceState.Text = "Đã chụp ảnh sắc nét — Sẵn sàng xác thực AI";
            badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
        }

        private async Task RetakeAsync()
        {
            _isCaptured = false;
            _capturedBase64 = null;
            _capturedLivenessFrames.Clear();
            _livenessCapturedStep = 0;
            _livenessOverlayPrompt = string.Empty;
            _photoSource = "Webcam";
            picCamera.Image = null;
            _capturedFrame?.Dispose();
            _capturedFrame = null;
            _bestRecentFrame?.Dispose();
            _bestRecentFrame = null;
            _bestRecentSharpness = 0;

            btnRetake.Visible = false;
            btnCapture.Visible = true;
            lblInlineError.Text = string.Empty;
            _toolTip.SetToolTip(lblInlineError, string.Empty);

            // Với chế độ chấm công ca: lấy thử thách Active Liveness ngẫu nhiên mới từ Server khi chụp lại
            if (!IsLoginMode && !IsAdminEnrollMode && _requireLivenessForWebcam)
            {
                try
                {
                    var chRes = await ApiService.GetAsync<LivenessChallengeDto>("api/shifts/liveness-challenge");
                    if (!_isClosing && !IsDisposed && chRes.Success && chRes.Data != null && LivenessChallenges.IsValid(chRes.Data.Challenge))
                    {
                        _livenessChallenge = LivenessChallenges.Normalize(chRes.Data.Challenge);
                    }
                }
                catch { }
            }

            if (lblLivenessPrompt != null && !lblLivenessPrompt.IsDisposed)
                lblLivenessPrompt.Text = BuildLivenessBoxInstructionText();

            if (_cameras.Count == 0)
            {
                btnCapture.Enabled = false;
                badgeFaceState.Text = _canUploadPhoto
                    ? "Không phát hiện webcam — Hãy chọn ảnh từ máy tính"
                    : "Không phát hiện webcam — Vui lòng kết nối webcam để xác thực";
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
                badgeFaceState.Text = "● Đưa duy nhất khuôn mặt vào chính giữa khung hình (đủ sáng)";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);
            }
        }

        private void PickPhotoFromFile()
        {
            if (!_canUploadPhoto) return;

            if (IsAdminEnrollMode)
            {
                int maxAdd = MaxAllowedNewSamples;
                if (maxAdd == 0)
                {
                    lblInlineError.Text = $"Nhân viên đã đủ {MaxEnrollSamples}/{MaxEnrollSamples} ảnh mẫu. Hãy tích 'Thay thế toàn bộ' để đăng ký lại.";
                    return;
                }

                using var ofd = new OpenFileDialog
                {
                    Title = $"Chọn 1–{maxAdd} ảnh chân dung nhân viên (nhiều góc/ánh sáng giúp AI nhận diện tốt hơn)",
                    Filter = "Ảnh chân dung (*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.jpg;*.jpeg;*.png;*.bmp",
                    Multiselect = true
                };
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                int added = 0;
                foreach (string file in ofd.FileNames)
                {
                    if (_queuedSamples.Count >= maxAdd) break;
                    try
                    {
                        using var loaded = Image.FromFile(file);
                        using var bmp = new Bitmap(loaded);
                        // Giữ độ phân giải cao hơn (max 960px) cho ảnh tải lên từ điện thoại để AI cắt chuẩn ngay cả khi chụp xa
                        string base64 = CompressPhotoToBase64(bmp, maxW: 960, maxH: 960, quality: 88L);
                        string fileLabel = Path.GetFileNameWithoutExtension(file);
                        if (string.IsNullOrWhiteSpace(fileLabel)) fileLabel = $"Ảnh tải lên #{_queuedSamples.Count + 1}";
                        if (fileLabel.Length > 36) fileLabel = fileLabel[..36];

                        _queuedSamples.Add(new QueuedFaceSample(CreateThumbnail(bmp), base64, "Upload", fileLabel));
                        added++;

                        if (_device == null)
                        {
                            picCamera.Image = null;
                            _capturedFrame?.Dispose();
                            _capturedFrame = new Bitmap(bmp);
                            picCamera.Image = _capturedFrame;
                        }
                    }
                    catch (Exception ex)
                    {
                        lblInlineError.Text = $"Không đọc được ảnh '{Path.GetFileName(file)}': {ex.Message}";
                    }
                }

                if (added > 0)
                {
                    lblInlineError.Text = string.Empty;
                    badgeFaceState.Text = $"✓ Đã thêm {added} ảnh từ máy ({_queuedSamples.Count}/{maxAdd}) — Bấm Lưu để AI kiểm tra";
                    badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
                    RefreshQueuedSamplesUi();
                }
                return;
            }

            using var singleOfd = new OpenFileDialog
            {
                Title = "Chọn ảnh khuôn mặt xác thực",
                Filter = "Ảnh khuôn mặt (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp"
            };
            if (singleOfd.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                using var loaded = Image.FromFile(singleOfd.FileName);
                var bmp = new Bitmap(loaded);
                string base64 = CompressPhotoToBase64(bmp, maxW: 960, maxH: 960, quality: 88L);

                _isCaptured = true;
                _photoSource = "Upload";
                _capturedLivenessFrames.Clear();
                _livenessCapturedStep = 0;
                _livenessOverlayPrompt = string.Empty;
                picCamera.Image = null;
                _capturedFrame?.Dispose();
                _capturedFrame = bmp;
                _capturedBase64 = base64;
                picCamera.Image = _capturedFrame;
                picCamera.Invalidate();

                btnCapture.Visible = false;
                btnRetake.Visible = true;
                lblInlineError.Text = string.Empty;
                badgeFaceState.Text = "Đã tải ảnh lên thành công — Sẵn sàng xác thực AI";
                badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Success);
                if (lblLivenessPrompt != null)
                    lblLivenessPrompt.Text = "Chế độ tải ảnh (Quản lý / Dự phòng) — Không yêu cầu cử động webcam.";
            }
            catch (Exception ex)
            {
                lblInlineError.Text = $"Không đọc được file ảnh: {ex.Message}";
            }
        }

        private static Bitmap CreateThumbnail(Image source)
        {
            const int thumbSize = 128;
            double ratio = Math.Min(1.0, Math.Min(thumbSize / (double)source.Width, thumbSize / (double)source.Height));
            int w = Math.Max(1, (int)Math.Round(source.Width * ratio));
            int h = Math.Max(1, (int)Math.Round(source.Height * ratio));
            var bmp = new Bitmap(w, h);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, 0, 0, w, h);
            return bmp;
        }

        private static string CompressPhotoToBase64(Image source, int maxW = 640, int maxH = 480, long quality = 88L)
        {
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
                encParams.Param[0] = new EncoderParameter(Encoder.Quality, quality);
                resized.Save(ms, jpegEncoder, encParams);
            }
            else
            {
                resized.Save(ms, ImageFormat.Jpeg);
            }

            return Convert.ToBase64String(ms.ToArray());
        }

        private async Task SubmitActionAsync()
        {
            if (IsAdminEnrollMode)
            {
                await SubmitAdminEnrollAsync();
                return;
            }

            // Nếu camera đang chạy mà người dùng bấm luôn Xác nhận -> tự động quét Liveness 3 bước hoặc chụp khung hình sắc nét nhất!
            if (string.IsNullOrEmpty(_capturedBase64) && _liveFrame != null)
            {
                if (_requireLivenessForWebcam)
                {
                    bool ok = await CaptureLivenessSequenceAsync();
                    if (!ok || _isClosing || IsDisposed) return;
                }
                else
                {
                    CaptureCurrentFrame();
                }
            }

            if (_faceVerificationEnabled && string.IsNullOrEmpty(_capturedBase64))
            {
                lblInlineError.Text = _canUploadPhoto
                    ? "Vui lòng quét khuôn mặt từ webcam (hoặc chọn ảnh từ máy nếu được phép) để xác thực."
                    : "Vui lòng quét khuôn mặt trực tiếp từ webcam để xác thực.";
                return;
            }

            if (_faceVerificationEnabled && _requireLivenessForWebcam && _photoSource == "Webcam" && _capturedLivenessFrames.Count < 2)
            {
                lblInlineError.Text = "Vui lòng bấm 'Quét Liveness (3 bước)' để thu đủ chuỗi khung hình cử động chống giả mạo.";
                return;
            }

            btnSubmit.Enabled = false;
            btnSubmit.Text = _faceVerificationEnabled ? "Đang xác thực AI & Liveness..." : "Đang xác nhận ca làm...";
            lblInlineError.Text = string.Empty;
            _toolTip.SetToolTip(lblInlineError, string.Empty);
            badgeFaceState.Text = _faceVerificationEnabled
                ? (_photoSource == "Webcam" && _requireLivenessForWebcam
                    ? "● AI đang kiểm tra 5 landmark Liveness & đối chiếu khuôn mặt..."
                    : "● AI đang phân tích đa góc & chuẩn hóa ánh sáng...")
                : "● Đang gửi xác nhận ca (chế độ dự phòng tắt Face AI)...";
            badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);

            try
            {
                List<string>? livenessFramesToSend = (_photoSource == "Webcam" && _capturedLivenessFrames.Count >= 2)
                    ? new List<string>(_capturedLivenessFrames)
                    : null;
                string? livenessChallengeToSend = (_photoSource == "Webcam" && _requireLivenessForWebcam)
                    ? _livenessChallenge
                    : null;

                if (IsLoginMode)
                {
                    string? chosenShift = null;
                    if (cboShift != null && cboShift.SelectedIndex >= 0 && cboShift.SelectedIndex < ShiftSchedules.All.Length)
                        chosenShift = ShiftSchedules.All[cboShift.SelectedIndex].Name;

                    var loginRes = await ApiService.PostAsync<FaceLoginVerifyRequest, LoginResponse>(
                        "api/auth/verify-face-login",
                        new FaceLoginVerifyRequest
                        {
                            FaceChallengeToken = _pendingLogin!.FaceChallengeToken ?? string.Empty,
                            AnhKhuonMatBase64 = _capturedBase64,
                            LivenessFramesBase64 = livenessFramesToSend,
                            LivenessChallenge = livenessChallengeToSend,
                            PhotoSource = _photoSource,
                            TenCa = chosenShift
                        });

                    if (_isClosing || IsDisposed) return;

                    if (!loginRes.Success || loginRes.Data == null)
                    {
                        lblInlineError.Text = loginRes.Message;
                        _toolTip.SetToolTip(lblInlineError, loginRes.Message);
                        badgeFaceState.Text = "✗ Xác thực AI / Liveness không đạt — Bấm 'Chụp lại'";
                        badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Danger);
                        return;
                    }

                    VerifiedLoginResponse = loginRes.Data;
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
                if (IsCheckOut)
                {
                    res = await ApiService.PostAsync<ShiftCheckOutRequest, ShiftAttendanceDto>("api/shifts/check-out", new ShiftCheckOutRequest
                    {
                        MaChamCong = _shiftState!.ActiveShift?.MaChamCong,
                        AnhKhuonMatBase64 = _capturedBase64,
                        LivenessFramesBase64 = livenessFramesToSend,
                        LivenessChallenge = livenessChallengeToSend,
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
                        LivenessFramesBase64 = livenessFramesToSend,
                        LivenessChallenge = livenessChallengeToSend,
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
                    NotificationService.Push(IsCheckOut ? "Chưa thể tan ca" : "Chưa thể vô ca", res.Message, NotificationKind.Warning);
                    return;
                }

                CompletedRecord = res.Data;
                NotificationService.Push(
                    IsCheckOut ? "Đã xác nhận tan ca" : "Đã xác nhận vô ca",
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

        private async Task SubmitAdminEnrollAsync()
        {
            // Nếu Quản lý chưa bấm 'Chụp thêm góc mặt' nhưng webcam đang mở -> tự chụp nhanh 1 ảnh sắc nét nhất
            if (_queuedSamples.Count == 0 && _liveFrame != null && MaxAllowedNewSamples > 0)
            {
                CaptureCurrentFrame();
            }

            if (_queuedSamples.Count == 0)
            {
                lblInlineError.Text = "Vui lòng chụp ít nhất 1 góc khuôn mặt bằng webcam hoặc chọn 1–5 ảnh chân dung từ máy tính.";
                return;
            }

            btnSubmit.Enabled = false;
            btnSubmit.Text = $"AI đang xử lý {_queuedSamples.Count} ảnh mẫu...";
            lblInlineError.Text = string.Empty;
            _toolTip.SetToolTip(lblInlineError, string.Empty);
            badgeFaceState.Text = "● AI đang trích xuất Dual-View TTA & kiểm tra chống trùng...";
            badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Info);

            try
            {
                var req = new BatchRegisterFaceRequest
                {
                    ReplaceExisting = chkReplaceExisting?.Checked ?? false,
                    Samples = _queuedSamples.Select(s => new RegisterFaceRequest
                    {
                        AnhKhuonMatBase64 = s.Base64,
                        PhotoSource = s.PhotoSource,
                        GhiChuGoc = s.Label
                    }).ToList()
                };

                var enrollRes = await ApiService.PostAsync<BatchRegisterFaceRequest, StaffFaceProfileDto>(
                    $"api/admin/staff/{_enrollTargetStaff!.MaNV}/face/batch",
                    req);

                if (_isClosing || IsDisposed) return;

                if (!enrollRes.Success || enrollRes.Data == null)
                {
                    lblInlineError.Text = enrollRes.Message;
                    _toolTip.SetToolTip(lblInlineError, enrollRes.Message);
                    badgeFaceState.Text = "✗ Có ảnh không đạt chuẩn AI — Kiểm tra lỗi & chọn lại";
                    badgeFaceState.ApplyTone(CafeTheme.SemanticTone.Danger);
                    NotificationService.Push("Đăng ký khuôn mặt thất bại", enrollRes.Message, NotificationKind.Warning, "staff");
                    return;
                }

                EnrolledFaceProfile = enrollRes.Data;
                NotificationService.Push("Đã lưu hồ sơ khuôn mặt AI", enrollRes.Message, NotificationKind.Success, "staff");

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

        private void CleanupBitmaps()
        {
            if (picCamera != null && !picCamera.IsDisposed)
                picCamera.Image = null;

            _liveFrame?.Dispose();
            _liveFrame = null;
            _bestRecentFrame?.Dispose();
            _bestRecentFrame = null;
            _capturedFrame?.Dispose();
            _capturedFrame = null;

            if (flpQueuedSamples != null && !flpQueuedSamples.IsDisposed)
            {
                foreach (Control ctrl in flpQueuedSamples.Controls)
                {
                    if (ctrl is PictureBox pb) pb.Image = null;
                }
            }
            foreach (var sample in _queuedSamples)
                sample.Dispose();
            _queuedSamples.Clear();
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
                CleanupBitmaps();

                if (dr != DialogResult.None)
                    DialogResult = dr;
                if (!IsDisposed && Visible)
                    Close();
                return;
            }

            _isClosing = true;
            _cameraStopped = true;
            CleanupBitmaps();
            _toolTip.Dispose();
        }
    }
}
