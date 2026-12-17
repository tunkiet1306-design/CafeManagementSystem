using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Media;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcManagerSupport : UserControl
    {
        private CheckBox chkShowHistory = null!;
        private PillBadge badgePending = null!;
        private FlowLayoutPanel flpRequests = null!;
        private List<SupportRequestDto> _requests = new();
        private readonly HashSet<int> _remindedIds = new();
        private System.Windows.Forms.Timer _tickTimer = null!;
        private bool _blinkPhase;

        public event Action? DataMutated;

        public UcManagerSupport()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await RefreshAsync();
            Disposed += (s, e) =>
            {
                _tickTimer?.Stop();
                _tickTimer?.Dispose();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "YÊU CẦU GỌI PHỤC VỤ & HỖ TRỢ",
                "Tiếp nhận và phản hồi yêu cầu gọi phục vụ từ khách hàng tại bàn");

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 420,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 16, 18, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(96, 36),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary
            };
            btnRefresh.Click += async (s, e) => await RefreshAsync();

            chkShowHistory = new CheckBox
            {
                Text = "Hiện cả đã xử lý",
                AutoSize = true,
                Margin = new Padding(8, 8, 6, 0),
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.TextPrimary
            };
            chkShowHistory.CheckedChanged += async (s, e) => await RefreshAsync();

            badgePending = new PillBadge
            {
                Text = "Đang chờ: 0",
                Size = new Size(106, 30),
                Margin = new Padding(0, 3, 6, 0)
            };
            badgePending.ApplyTone(CafeTheme.SemanticTone.Danger);

            hdrRight.Controls.AddRange(new Control[] { btnRefresh, chkShowHistory, badgePending });
            header.Controls.Add(hdrRight);

            flpRequests = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(20, 16, 20, 16),
                BackColor = CafeTheme.CreamBg
            };

            Controls.Add(flpRequests);
            Controls.Add(header);

            _tickTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _tickTimer.Tick += TickTimer_Tick;
            _tickTimer.Start();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void TickTimer_Tick(object? sender, EventArgs e)
        {
            if (IsDisposed) return;
            _blinkPhase = !_blinkPhase;

            foreach (Control c in flpRequests.Controls)
            {
                if (c is not RoundedPanel card || card.Tag is not SupportCardTag tag) continue;
                if (tag.Item.TrangThai != "ChoXuLy") continue;

                var elapsed = DateTime.Now - tag.Item.ThoiGianGui;
                if (elapsed.TotalSeconds < 0) elapsed = TimeSpan.Zero;
                tag.TimerLabel.Text = $"Chờ {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";

                // Nhấp nháy cảnh báo
                card.BorderColor = _blinkPhase ? CafeTheme.DangerRed : CafeTheme.WarningAmber;
                card.BorderThickness = _blinkPhase ? 2.4f : 1.4f;
                card.Invalidate();

                // UC11 alt flow 4.1: Phát lại âm thanh nhắc nhở lần 2 nếu quá 3 phút chưa xử lý
                if (elapsed.TotalMinutes >= 3 && !_remindedIds.Contains(tag.Item.MaYC))
                {
                    _remindedIds.Add(tag.Item.MaYC);
                    SystemSounds.Exclamation.Play();
                }
            }
        }

        public async Task RefreshAsync()
        {
            bool onlyPending = !chkShowHistory.Checked;
            var res = await ApiService.GetAsync<List<SupportRequestDto>>($"api/support/list?onlyPending={onlyPending.ToString().ToLowerInvariant()}");
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success || res.Data == null) return;

            _requests = res.Data;
            int pendingCount = _requests.Count(x => x.TrangThai == "ChoXuLy");
            badgePending.Text = $"Đang chờ: {pendingCount}";
            badgePending.ApplyTone(pendingCount > 0 ? CafeTheme.SemanticTone.Danger : CafeTheme.SemanticTone.Success);

            RenderRequests();
        }

        private void RenderRequests()
        {
            flpRequests.SuspendLayout();
            while (flpRequests.Controls.Count > 0)
            {
                var old = flpRequests.Controls[0];
                flpRequests.Controls.RemoveAt(0);
                old.Dispose();
            }

            if (_requests.Count == 0)
            {
                var emptyCard = new RoundedPanel
                {
                    Size = new Size(500, 110),
                    Margin = new Padding(6),
                    BorderRadius = 14,
                    FillColor = Color.White,
                    BorderColor = CafeTheme.BorderNormal
                };
                emptyCard.Controls.Add(new Label
                {
                    Text = "Không có yêu cầu hỗ trợ nào đang chờ xử lý.\nKhi khách bấm 'Gọi phục vụ' hoặc 'Gọi thanh toán', cảnh báo sẽ hiện ngay tại đây!",
                    Font = CafeTheme.FontBody(10f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(22, 30),
                    Size = new Size(456, 54)
                });
                flpRequests.Controls.Add(emptyCard);
            }
            else
            {
                foreach (var req in _requests)
                    flpRequests.Controls.Add(CreateSupportCard(req));
            }

            flpRequests.ResumeLayout();
        }

        private Control CreateSupportCard(SupportRequestDto req)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            bool isPending = req.TrangThai == "ChoXuLy";
            bool isPayReq = req.NoiDungYeuCau.Contains("thanh toán", StringComparison.OrdinalIgnoreCase);
            Color accent = !isPending ? CafeTheme.SuccessGreen : (isPayReq ? CafeTheme.WarningAmber : CafeTheme.DangerRed);

            int cw = S(412);
            int pad = S(16);
            int innerW = cw - pad * 2;

            string formattedContent = req.NoiDungYeuCau.Contains(" • ")
                ? string.Join("\n", req.NoiDungYeuCau.Split(" • ", StringSplitOptions.RemoveEmptyEntries).Select(p => $"• {p.Trim()}"))
                : req.NoiDungYeuCau;

            var contentFont = CafeTheme.FontBodyBold(9.8f);
            int contentH = Math.Max(
                S(44),
                TextRenderer.MeasureText(formattedContent, contentFont, new Size(innerW, 0), TextFormatFlags.WordBreak).Height + S(8));
            int ch = Math.Max(S(186), S(136) + contentH);

            var card = new RoundedPanel
            {
                Size = new Size(cw, ch),
                Margin = new Padding(0, 0, S(16), S(16)),
                BorderRadius = S(14),
                FillColor = Color.White,
                BorderColor = isPending ? accent : CafeTheme.BorderNormal,
                BorderThickness = isPending ? 2f : 1.1f,
                TopAccentColor = accent,
                TopAccentHeight = S(8)
            };

            card.Controls.Add(new Label
            {
                Text = $"{req.TenBan}  •  #{req.MaYC}",
                Font = CafeTheme.FontHeading(12.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(pad, S(18)),
                Size = new Size(innerW - S(124), S(28)),
                AutoEllipsis = true
            });

            var lblTimer = new PillBadge
            {
                Text = isPending ? "Chờ 00:00" : "ĐÃ XỬ LÝ",
                Location = new Point(cw - pad - S(118), S(18)),
                Size = new Size(S(118), S(28))
            };
            lblTimer.ApplyTone(!isPending
                ? CafeTheme.SemanticTone.Success
                : (isPayReq ? CafeTheme.SemanticTone.Warning : CafeTheme.SemanticTone.Danger));
            card.Controls.Add(lblTimer);

            card.Controls.Add(new Label
            {
                Text = $"Gửi lúc: {req.ThoiGianGui:HH:mm:ss dd/MM/yyyy}",
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(pad, S(48)),
                Size = new Size(innerW, S(20))
            });

            card.Controls.Add(new Label
            {
                Text = formattedContent,
                UseMnemonic = false,
                Font = contentFont,
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(pad, S(74)),
                Size = new Size(innerW, contentH)
            });

            if (isPending)
            {
                int btnY = ch - S(54);
                int btnW = isPayReq ? (innerW - S(10)) / 2 : innerW;
                var btnDone = new RoundedButton
                {
                    Text = "HOÀN TẤT XỬ LÝ",
                    Location = new Point(pad, btnY),
                    Size = new Size(btnW, S(40)),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    Font = CafeTheme.FontBodyBold(9.2f)
                };
                btnDone.Click += async (s, e) => await ResolveAsync(req, btnDone);
                card.Controls.Add(btnDone);

                if (isPayReq)
                {
                    var btnPay = new RoundedButton
                    {
                        Text = "Mở Thanh toán",
                        Location = new Point(pad + btnW + S(10), btnY),
                        Size = new Size(btnW, S(40)),
                        NormalColor = CafeTheme.InfoBlue,
                        HoverColor = Color.FromArgb(32, 86, 145),
                        Font = CafeTheme.FontBodyBold(9.2f)
                    };
                    btnPay.Click += async (s, e) =>
                    {
                        using var dlg = new FrmPaymentDialog(req.MaBan);
                        dlg.ShowDialog(FindForm());
                        if (IsDisposed || !IsHandleCreated) return;
                        await RefreshAsync();
                        if (!IsDisposed) DataMutated?.Invoke();
                    };
                    card.Controls.Add(btnPay);
                }
            }
            else
            {
                card.Controls.Add(new Label
                {
                    Text = "✓ Nhân viên đã hỗ trợ hoàn tất yêu cầu này.",
                    Font = CafeTheme.FontSmall(9f),
                    ForeColor = CafeTheme.SuccessGreen,
                    Location = new Point(pad, ch - S(42)),
                    AutoSize = true
                });
            }

            card.Tag = new SupportCardTag(req, lblTimer);
            return card;
        }

        private async Task ResolveAsync(SupportRequestDto req, RoundedButton btnDone)
        {
            btnDone.Enabled = false;
            btnDone.Text = "Đang xử lý...";
            try
            {
                var res = await ApiService.PostAsync<object, string>($"api/support/{req.MaYC}/resolve", new { });
                if (IsDisposed || !IsHandleCreated) return;
                if (!res.Success)
                {
                    NotificationService.Push("Lỗi xử lý hỗ trợ", res.Message, NotificationKind.Warning, "support");
                    return;
                }

                NotificationService.Push("Đã hoàn tất hỗ trợ", res.Message, NotificationKind.Success, "support");
                _remindedIds.Remove(req.MaYC);
                await RefreshAsync();
                DataMutated?.Invoke();
            }
            finally
            {
                if (!IsDisposed && !btnDone.IsDisposed)
                {
                    btnDone.Enabled = true;
                    btnDone.Text = "HOÀN TẤT XỬ LÝ";
                }
            }
        }

        private sealed record SupportCardTag(SupportRequestDto Item, PillBadge TimerLabel);
    }
}
