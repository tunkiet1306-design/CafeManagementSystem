using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Forms;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcSupportRequests : UserControl
    {
        private RoundedButton btnFilterPending = null!;
        private RoundedButton btnFilterResolved = null!;
        private RoundedButton btnFilterAll = null!;
        private CheckBox chkReminderSound = null!;
        private RoundedButton btnRefresh = null!;
        private Label lblAlertSummary = null!;
        private FlowLayoutPanel flpRequests = null!;

        private string _activeFilter = "ChoXuLy";
        private List<SupportRequestDto> _requests = new();
        private readonly List<SupportCardVisual> _pendingVisuals = new();
        private bool _isLoading = false;
        private bool _blinkPhase = false;
        private DateTime _lastOverdueReminderAt = DateTime.MinValue;

        // Timer nhấp nháy thẻ đang ChoXuLy + cập nhật đồng hồ chờ mỗi 800ms
        private readonly System.Windows.Forms.Timer _blinkTimer = new();
        // Timer kiểm tra định kỳ các yêu cầu quá 3 phút chưa xử lý để nhắc âm thanh
        private readonly System.Windows.Forms.Timer _overdueCheckTimer = new();

        private const int OverdueThresholdMinutes = 3;
        private const int ReminderRepeatSeconds = 30;

        public UcSupportRequests()
        {
            DoubleBuffered = true;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            BuildUI();
            SubscribeSignalR();
            SetupTimers();

            Load += async (s, e) => await LoadSupportRequestsAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();

            // 1. Thanh lọc & tùy chọn chuông nhắc
            var pnlTopBar = new RoundedPanel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BorderRadius = 12,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Padding = new Padding(12, 11, 12, 11)
            };

            btnFilterPending = CreateFilterButton("● Chờ xử lý (0)", "ChoXuLy", new Point(14, 13), 146);
            btnFilterResolved = CreateFilterButton("✓ Đã xử lý (0)", "DaXuLy", new Point(168, 13), 138);
            btnFilterAll = CreateFilterButton("Tất cả (0)", "All", new Point(314, 13), 112);

            var pnlRightTools = new Panel
            {
                Dock = DockStyle.Right,
                Width = 358,
                BackColor = Color.Transparent
            };

            chkReminderSound = new CheckBox
            {
                Text = "Nhắc âm thanh khi quá 3 phút",
                Checked = true,
                AutoSize = true,
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(6, 11),
                Cursor = Cursors.Hand
            };

            btnRefresh = new RoundedButton
            {
                Text = "↻ Làm mới",
                Location = new Point(250, 2),
                Size = new Size(106, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.SoftInputBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                ForeColor = CafeTheme.TextPrimary,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnRefresh.Click += async (s, e) => await LoadSupportRequestsAsync();

            pnlRightTools.Controls.AddRange(new Control[] { chkReminderSound, btnRefresh });

            pnlTopBar.Controls.AddRange(new Control[]
            {
                btnFilterPending, btnFilterResolved, btnFilterAll, pnlRightTools
            });

            // 2. Dải thông báo tình trạng hàng chờ hỗ trợ
            var pnlSummary = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = Color.Transparent
            };

            lblAlertSummary = new Label
            {
                Text = "Đang tải danh sách yêu cầu hỗ trợ tại bàn...",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(4, 10),
                AutoSize = true
            };
            pnlSummary.Controls.Add(lblAlertSummary);

            // 3. Danh sách thẻ yêu cầu hỗ trợ
            var pnlListHost = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                BorderRadius = 14,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Padding = new Padding(14)
            };

            flpRequests = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.Transparent,
                Padding = new Padding(4)
            };
            pnlListHost.Controls.Add(flpRequests);

            Controls.Add(pnlListHost);
            Controls.Add(pnlSummary);
            Controls.Add(pnlTopBar);

            UpdateFilterButtonsAppearance();
            ResumeLayout(false);
        }

        private RoundedButton CreateFilterButton(string text, string filterKey, Point location, int width)
        {
            var btn = new RoundedButton
            {
                Text = text,
                Tag = filterKey,
                Location = location,
                Size = new Size(width, 38),
                BorderRadius = 9,
                Font = CafeTheme.FontBodyBold(8.8f)
            };
            btn.Click += (s, e) =>
            {
                _activeFilter = filterKey;
                UpdateFilterButtonsAppearance();
                RenderRequestCards();
            };
            return btn;
        }

        private void UpdateFilterButtonsAppearance()
        {
            var buttons = new[] { btnFilterPending, btnFilterResolved, btnFilterAll };
            foreach (var btn in buttons)
            {
                string key = btn.Tag?.ToString() ?? "All";
                bool active = key == _activeFilter;

                if (active)
                {
                    btn.NormalColor = key switch
                    {
                        "ChoXuLy" => CafeTheme.WarningAmber,
                        "DaXuLy" => CafeTheme.SuccessGreen,
                        _ => CafeTheme.CoffeePrimary
                    };
                    btn.HoverColor = btn.NormalColor;
                    btn.ForeColor = Color.White;
                    btn.BorderThickness = 0f;
                }
                else
                {
                    btn.NormalColor = CafeTheme.CreamBg;
                    btn.HoverColor = CafeTheme.SoftInputBg;
                    btn.ForeColor = CafeTheme.TextPrimary;
                    btn.BorderColor = CafeTheme.BorderNormal;
                    btn.BorderThickness = 1f;
                }
                btn.Invalidate();
            }
        }

        private void SetupTimers()
        {
            _blinkTimer.Interval = 750;
            _blinkTimer.Tick += BlinkTimer_Tick;
            _blinkTimer.Start();

            _overdueCheckTimer.Interval = 10000;
            _overdueCheckTimer.Tick += OverdueCheckTimer_Tick;
            _overdueCheckTimer.Start();
        }

        private void BlinkTimer_Tick(object? sender, EventArgs e)
        {
            if (IsDisposed || _pendingVisuals.Count == 0) return;

            _blinkPhase = !_blinkPhase;
            int overdueCount = 0;

            foreach (var visual in _pendingVisuals)
            {
                if (visual.Card.IsDisposed) continue;

                TimeSpan elapsed = DateTime.Now - visual.Request.ThoiGianGui;
                if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

                bool isOverdue = elapsed.TotalMinutes >= OverdueThresholdMinutes;
                if (isOverdue) overdueCount++;

                visual.ElapsedLabel.Text = isOverdue
                    ? $"⚠ QUÁ HẠN {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}"
                    : $"⏱ Chờ {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
                visual.ElapsedLabel.ForeColor = isOverdue ? CafeTheme.DangerRed : CafeTheme.WarningAmber;

                if (isOverdue)
                {
                    visual.Card.BorderColor = _blinkPhase ? CafeTheme.DangerRed : CafeTheme.WarningAmber;
                    visual.Card.FillColor = _blinkPhase
                        ? Color.FromArgb(255, 232, 232)
                        : Color.FromArgb(255, 246, 242);
                    visual.StatusPill.BackColor = _blinkPhase ? CafeTheme.DangerRed : Color.FromArgb(220, 68, 55);
                    visual.StatusPill.Text = "KHẨN • QUÁ 3P";
                }
                else
                {
                    visual.Card.BorderColor = _blinkPhase ? CafeTheme.WarningAmber : CafeTheme.BorderNormal;
                    visual.Card.FillColor = _blinkPhase
                        ? Color.FromArgb(255, 247, 224)
                        : Color.FromArgb(255, 252, 244);
                    visual.StatusPill.BackColor = CafeTheme.WarningAmber;
                    visual.StatusPill.Text = "CHỜ XỬ LÝ";
                }

                visual.Card.Invalidate();
            }

            UpdateSummaryText(overdueCount);
        }

        private void OverdueCheckTimer_Tick(object? sender, EventArgs e)
        {
            if (IsDisposed || !chkReminderSound.Checked) return;

            bool hasOverdue = _requests.Any(r =>
                r.TrangThai == "ChoXuLy" &&
                (DateTime.Now - r.ThoiGianGui).TotalMinutes >= OverdueThresholdMinutes);

            if (hasOverdue && (DateTime.Now - _lastOverdueReminderAt).TotalSeconds >= ReminderRepeatSeconds)
            {
                _lastOverdueReminderAt = DateTime.Now;
                SystemSounds.Exclamation.Play();
            }
        }

        // =====================================================================
        // TẢI DỮ LIỆU & HIỂN THỊ DANH SÁCH YÊU CẦU HỖ TRỢ
        // =====================================================================

        public async Task LoadSupportRequestsAsync()
        {
            if (_isLoading) return;
            _isLoading = true;
            btnRefresh.Enabled = false;

            try
            {
                var res = await ApiService.GetAsync<List<SupportRequestDto>>("api/pos/support-requests?status=All");
                if (IsDisposed) return;

                if (!res.Success || res.Data == null)
                {
                    lblAlertSummary.Text = $"Lỗi tải yêu cầu hỗ trợ: {res.Message}";
                    return;
                }

                _requests = res.Data;
                UpdateCounts();
                RenderRequestCards();
                await SyncParentBadgesAsync();
            }
            finally
            {
                if (!IsDisposed) btnRefresh.Enabled = true;
                _isLoading = false;
            }
        }

        private void UpdateCounts()
        {
            int pending = _requests.Count(r => r.TrangThai == "ChoXuLy");
            int resolved = _requests.Count(r => r.TrangThai == "DaXuLy");
            int total = _requests.Count;

            btnFilterPending.Text = $"● Chờ xử lý ({pending})";
            btnFilterResolved.Text = $"✓ Đã xử lý ({resolved})";
            btnFilterAll.Text = $"Tất cả ({total})";

            int overdue = _requests.Count(r =>
                r.TrangThai == "ChoXuLy" &&
                (DateTime.Now - r.ThoiGianGui).TotalMinutes >= OverdueThresholdMinutes);
            UpdateSummaryText(overdue);
        }

        private void UpdateSummaryText(int overdueCount)
        {
            int pending = _requests.Count(r => r.TrangThai == "ChoXuLy");
            if (pending == 0)
            {
                lblAlertSummary.Text = "✓ Hiện không có yêu cầu hỗ trợ nào đang chờ xử lý.";
                lblAlertSummary.ForeColor = CafeTheme.SuccessGreen;
            }
            else if (overdueCount > 0)
            {
                lblAlertSummary.Text = $"⚠ Đang có {pending} yêu cầu chờ xử lý — TRONG ĐÓ {overdueCount} YÊU CẦU ĐÃ QUÁ 3 PHÚT! Vui lòng hỗ trợ khách ngay.";
                lblAlertSummary.ForeColor = CafeTheme.DangerRed;
            }
            else
            {
                lblAlertSummary.Text = $"Đang có {pending} yêu cầu hỗ trợ chờ xử lý (ưu tiên FIFO cũ nhất lên trước).";
                lblAlertSummary.ForeColor = CafeTheme.WarningAmber;
            }
        }

        private void RenderRequestCards()
        {
            flpRequests.SuspendLayout();
            flpRequests.Controls.Clear();
            _pendingVisuals.Clear();

            IEnumerable<SupportRequestDto> query = _requests;
            if (_activeFilter != "All")
            {
                query = query.Where(r => r.TrangThai == _activeFilter);
            }

            var list = query.ToList();
            if (list.Count == 0)
            {
                flpRequests.Controls.Add(new Label
                {
                    Text = _activeFilter == "ChoXuLy"
                        ? "Tuyệt vời! Tất cả yêu cầu hỗ trợ tại bàn đều đã được xử lý."
                        : "Chưa có yêu cầu hỗ trợ nào trong mục này.",
                    Font = CafeTheme.FontBody(10f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Margin = new Padding(12, 24, 12, 12)
                });
                flpRequests.ResumeLayout();
                return;
            }

            foreach (var req in list)
            {
                flpRequests.Controls.Add(CreateSupportCard(req));
            }

            flpRequests.ResumeLayout();
        }

        private Control CreateSupportCard(SupportRequestDto req)
        {
            bool isPending = req.TrangThai == "ChoXuLy";
            int cardWidth = 342;

            TimeSpan elapsed = DateTime.Now - req.ThoiGianGui;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            bool isOverdue = isPending && elapsed.TotalMinutes >= OverdueThresholdMinutes;

            var card = new RoundedPanel
            {
                Size = new Size(cardWidth, 206),
                BorderRadius = 13,
                FillColor = isPending
                    ? (isOverdue ? Color.FromArgb(255, 236, 236) : Color.FromArgb(255, 250, 236))
                    : CafeTheme.CreamBg,
                BorderColor = isPending
                    ? (isOverdue ? CafeTheme.DangerRed : CafeTheme.WarningAmber)
                    : CafeTheme.BorderNormal,
                BorderThickness = isPending ? 2f : 1f,
                Margin = new Padding(8)
            };

            string tenBan = string.IsNullOrWhiteSpace(req.TenBan) ? $"Bàn {req.MaBan}" : req.TenBan;
            var lblTable = new Label
            {
                Text = $"{tenBan}  •  #{req.MaYC}",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(14, 14),
                Size = new Size(195, 26),
                AutoEllipsis = true
            };

            var lblStatusPill = new Label
            {
                Text = isPending ? (isOverdue ? "KHẨN • QUÁ 3P" : "CHỜ XỬ LÝ") : "ĐÃ XỬ LÝ",
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = isPending
                    ? (isOverdue ? CafeTheme.DangerRed : CafeTheme.WarningAmber)
                    : CafeTheme.SuccessGreen,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(cardWidth - 122, 15),
                Size = new Size(108, 22)
            };

            var lblTime = new Label
            {
                Text = $"Gửi lúc: {req.ThoiGianGui:HH:mm:ss  dd/MM}",
                Font = CafeTheme.FontSmall(8.4f),
                ForeColor = CafeTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(14, 42),
                Size = new Size(165, 18)
            };

            var lblElapsed = new Label
            {
                Text = isPending
                    ? (isOverdue
                        ? $"⚠ QUÁ HẠN {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}"
                        : $"⏱ Chờ {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}")
                    : "✓ Đã hoàn tất",
                Font = CafeTheme.FontBodyBold(8.6f),
                ForeColor = isPending
                    ? (isOverdue ? CafeTheme.DangerRed : CafeTheme.WarningAmber)
                    : CafeTheme.SuccessGreen,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(182, 41),
                Size = new Size(146, 20)
            };

            var pnlContentBox = new RoundedPanel
            {
                Location = new Point(14, 68),
                Size = new Size(cardWidth - 28, 72),
                BorderRadius = 9,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };

            var lblContent = new Label
            {
                Text = req.NoiDungYeuCau,
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(10, 8),
                Size = new Size(cardWidth - 48, 56)
            };
            pnlContentBox.Controls.Add(lblContent);

            card.Controls.AddRange(new Control[]
            {
                lblTable, lblStatusPill, lblTime, lblElapsed, pnlContentBox
            });

            if (isPending)
            {
                var btnResolve = new RoundedButton
                {
                    Text = "✓ HOÀN TẤT XỬ LÝ",
                    Location = new Point(14, 150),
                    Size = new Size(cardWidth - 28, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnResolve.Click += async (s, e) => await ResolveRequestAsync(req, btnResolve);
                card.Controls.Add(btnResolve);

                _pendingVisuals.Add(new SupportCardVisual(req, card, lblElapsed, lblStatusPill));
            }
            else
            {
                var lblDone = new Label
                {
                    Text = "Yêu cầu này đã được nhân viên hỗ trợ xong.",
                    Font = CafeTheme.FontSmall(8.6f),
                    ForeColor = CafeTheme.SuccessGreen,
                    BackColor = Color.FromArgb(236, 249, 241),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Location = new Point(14, 152),
                    Size = new Size(cardWidth - 28, 38)
                };
                card.Controls.Add(lblDone);
            }

            return card;
        }

        private async Task ResolveRequestAsync(SupportRequestDto req, RoundedButton triggerButton)
        {
            triggerButton.Enabled = false;
            string oldText = triggerButton.Text;
            triggerButton.Text = "Đang cập nhật...";

            try
            {
                var payload = new ResolveSupportRequest
                {
                    MaNV = AppSession.CurrentUser?.UserId ?? 0
                };

                var res = await ApiService.PostAsync<ResolveSupportRequest, SupportRequestDto>(
                    $"api/pos/support-requests/{req.MaYC}/resolve", payload);

                if (IsDisposed) return;

                if (!res.Success)
                {
                    MessageBox.Show(res.Message, "Không thể cập nhật yêu cầu",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                await LoadSupportRequestsAsync();
            }
            finally
            {
                if (!IsDisposed && !triggerButton.IsDisposed)
                {
                    triggerButton.Enabled = true;
                    triggerButton.Text = oldText;
                }
            }
        }

        private async Task SyncParentBadgesAsync()
        {
            if (FindForm() is FrmManagerMain parentShell)
            {
                await parentShell.RefreshBadgesAsync();
            }
        }

        // =====================================================================
        // ĐỒNG BỘ SIGNALR REAL-TIME & GIẢI PHÓNG TÀI NGUYÊN
        // =====================================================================

        private void SubscribeSignalR()
        {
            SignalRService.OnSupportRequestReceived += HandleSupportRequestReceived;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _blinkTimer.Stop();
                _blinkTimer.Tick -= BlinkTimer_Tick;
                _blinkTimer.Dispose();

                _overdueCheckTimer.Stop();
                _overdueCheckTimer.Tick -= OverdueCheckTimer_Tick;
                _overdueCheckTimer.Dispose();

                SignalRService.OnSupportRequestReceived -= HandleSupportRequestReceived;
            }
            base.Dispose(disposing);
        }

        private void HandleSupportRequestReceived(SupportRequestDto req)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                SystemSounds.Exclamation.Play();
                await LoadSupportRequestsAsync();
            });
        }

        private sealed class SupportCardVisual
        {
            public SupportRequestDto Request { get; }
            public RoundedPanel Card { get; }
            public Label ElapsedLabel { get; }
            public Label StatusPill { get; }

            public SupportCardVisual(SupportRequestDto request, RoundedPanel card, Label elapsedLabel, Label statusPill)
            {
                Request = request;
                Card = card;
                ElapsedLabel = elapsedLabel;
                StatusPill = statusPill;
            }
        }
    }
}