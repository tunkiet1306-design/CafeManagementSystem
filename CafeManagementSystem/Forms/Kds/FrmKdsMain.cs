using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Media;

namespace CafeManagementSystem.Forms.Kds
{
    public class FrmKdsMain : Form
    {
        private FlowLayoutPanel flpQueue = null!;
        private Label lblQueueCount = null!;
        private Label lblClock = null!;
        private System.Windows.Forms.Timer _waitTimer = null!;

        private readonly List<KdsOrderCardDto> _orders = new();
        private readonly Dictionary<int, PillBadge> _timerLabels = new();
        private readonly Dictionary<int, RoundedPanel> _timerCards = new();
        private PillBadge badgeConn = null!;
        private RoundedButton btnSound = null!;
        private bool _soundEnabled = true;
        private int _completedSessionCount = 0;

        public FrmKdsMain()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadQueueAsync();
            SignalRService.OnOrderPushedToKds += HandleOrderPushed;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnConnectionStateChanged += HandleConnectionChanged;

            FormClosed += (s, e) =>
            {
                SignalRService.OnOrderPushedToKds -= HandleOrderPushed;
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
                SignalRService.OnConnectionStateChanged -= HandleConnectionChanged;
                _waitTimer?.Stop();
                _waitTimer?.Dispose();
            };
        }

        private void BuildUI()
        {
            SuspendLayout();

            var user = AppSession.CurrentUser!;
            Text = "Màn hình Pha chế (KDS) — The UIT Coffee";
            ClientSize = new Size(1320, 780);
            MinimumSize = new Size(1040, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            // ================= 1. TOP HEADER BAR =================
            var header = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = CafeTheme.EspressoDark };

            var lblTitle = new Label
            {
                Text = "BARISTA KDS • HÀNG ĐỢI PHA CHẾ (FIFO)",
                Font = CafeTheme.FontHeading(15.5f),
                ForeColor = Color.White,
                Location = new Point(26, 12),
                AutoSize = true
            };

            var lblUser = new Label
            {
                Text = $"Pha chế: {user.FullName}  •  Nhóm SignalR: {user.SignalRGroup}",
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.CaramelAccent,
                Location = new Point(26, 44),
                AutoSize = true
            };

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 650,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 18, 22, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Size = new Size(112, 40),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48)
            };
            btnLogout.Click += (s, e) => Close();

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(106, 40),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f
            };
            btnRefresh.Click += async (s, e) => await LoadQueueAsync();

            btnSound = new RoundedButton
            {
                Text = "Âm báo: BẬT",
                Size = new Size(116, 40),
                Margin = new Padding(8, 0, 0, 0),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontSmall(8.8f)
            };
            btnSound.Click += (s, e) =>
            {
                _soundEnabled = !_soundEnabled;
                btnSound.Text = _soundEnabled ? "Âm báo: BẬT" : "Âm báo: TẮT";
                btnSound.NormalColor = _soundEnabled ? CafeTheme.CoffeePrimary : CafeTheme.TextSecondary;
                btnSound.Invalidate();
            };

            lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss"),
                Font = CafeTheme.FontBodyBold(10.5f),
                ForeColor = Color.FromArgb(235, 225, 215),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(92, 40),
                Margin = new Padding(8, 0, 0, 0)
            };

            badgeConn = new PillBadge
            {
                Text = SignalRService.IsConnected ? "● SignalR Online" : "● Offline",
                FillColor = SignalRService.IsConnected ? CafeTheme.SuccessGreen : CafeTheme.WarningAmber,
                Size = new Size(138, 28),
                Margin = new Padding(0, 6, 4, 0)
            };

            hdrRight.Controls.AddRange(new Control[] { btnLogout, btnRefresh, btnSound, lblClock, badgeConn });
            header.Controls.AddRange(new Control[] { lblTitle, lblUser, hdrRight });

            // ================= 2. LEGEND & QUEUE BAR =================
            var statusBar = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White };
            statusBar.Paint += (s, e) =>
            {
                using var p = new Pen(CafeTheme.BorderNormal);
                e.Graphics.DrawLine(p, 0, statusBar.Height - 1, statusBar.Width, statusBar.Height - 1);
            };

            var flpLegend = new FlowLayoutPanel
            {
                Location = new Point(22, 10),
                Size = new Size(760, 32),
                BackColor = Color.Transparent,
                WrapContents = false
            };
            flpLegend.Controls.Add(CreateLegendBadge("Mới nhận (< 5 phút)", CafeTheme.SuccessGreen));
            flpLegend.Controls.Add(CreateLegendBadge("Đang chờ (5 - 10 phút)", CafeTheme.WarningAmber));
            flpLegend.Controls.Add(CreateLegendBadge("Cần ưu tiên (> 10 phút)", CafeTheme.DangerRed));

            lblQueueCount = new Label
            {
                Text = "Đang tải hàng đợi...",
                Font = CafeTheme.FontBodyBold(10f),
                ForeColor = CafeTheme.CoffeePrimary,
                TextAlign = ContentAlignment.MiddleRight,
                Dock = DockStyle.Right,
                Width = 440,
                Padding = new Padding(0, 0, 24, 0)
            };

            statusBar.Controls.AddRange(new Control[] { flpLegend, lblQueueCount });

            // ================= 3. FIFO QUEUE CARDS =================
            flpQueue = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(22, 18, 22, 18),
                BackColor = CafeTheme.CreamBg
            };

            Controls.Add(flpQueue);
            Controls.Add(statusBar);
            Controls.Add(header);

            _waitTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _waitTimer.Tick += (s, e) => RefreshWaitTimers();
            _waitTimer.Start();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private Panel CreateLegendBadge(string text, Color color)
        {
            var p = new Panel { AutoSize = true, Height = 28, Margin = new Padding(0, 0, 22, 0), BackColor = Color.Transparent };
            var dot = new Panel { Location = new Point(0, 7), Size = new Size(14, 14), BackColor = color };
            var lbl = new Label
            {
                Text = text,
                Font = CafeTheme.FontSmall(9.2f),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(20, 4),
                AutoSize = true
            };
            p.Controls.AddRange(new Control[] { dot, lbl });
            return p;
        }

        private async Task LoadQueueAsync()
        {
            var res = await ApiService.GetAsync<List<KdsOrderCardDto>>("api/kds/queue");
            if (IsDisposed || !IsHandleCreated) return;

            if (!res.Success || res.Data == null)
            {
                MessageBox.Show(res.Message, "Lỗi tải hàng đợi KDS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _orders.Clear();
            _orders.AddRange(res.Data.OrderBy(o => o.NgayLap).ThenBy(o => o.MaHD));
            RenderQueue();
        }

        private void HandleOrderPushed(OrderDto order)
        {
            if (!IsHandleCreated || IsDisposed) return;

            BeginInvoke(() =>
            {
                if (_orders.All(x => x.MaHD != order.MaHD))
                {
                    _orders.Add(new KdsOrderCardDto
                    {
                        MaHD = order.MaHD,
                        NgayLap = order.NgayLap,
                        MaBan = order.MaBan,
                        TenBan = order.TenBan,
                        TenKH = order.TenKH,
                        TrangThaiDon = order.TrangThaiDon,
                        Items = order.Items
                    });
                    var sorted = _orders.OrderBy(o => o.NgayLap).ThenBy(o => o.MaHD).ToList();
                    _orders.Clear();
                    _orders.AddRange(sorted);
                    if (_soundEnabled) SystemSounds.Beep.Play();
                    RenderQueue();
                }
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;

            BeginInvoke(async () =>
            {
                if (evt.TrangThaiDon == OrderStatus.DangPhaChe)
                {
                    if (_orders.All(x => x.MaHD != evt.MaHD))
                        await LoadQueueAsync();
                    return;
                }

                int removed = _orders.RemoveAll(x => x.MaHD == evt.MaHD);
                if (removed > 0)
                    RenderQueue();
            });
        }

        private void RenderQueue()
        {
            flpQueue.SuspendLayout();
            flpQueue.Controls.Clear();
            _timerLabels.Clear();
            _timerCards.Clear();

            lblQueueCount.Text = $"Đang chờ pha chế: {_orders.Count} đơn  •  Đã xong phiên này: {_completedSessionCount} đơn";

            if (_orders.Count == 0)
            {
                var emptyCard = new RoundedPanel
                {
                    Size = new Size(540, 150),
                    Margin = new Padding(12),
                    BorderRadius = 14,
                    FillColor = Color.White,
                    BorderColor = CafeTheme.BorderNormal
                };
                emptyCard.Controls.Add(new Label
                {
                    Text = "Hiện chưa có đơn nào trong hàng đợi pha chế.\nĐơn mới khi Quầy duyệt sẽ tự động xuất hiện tại đây!",
                    Font = CafeTheme.FontSubHeading(11f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(24, 42),
                    Size = new Size(490, 66)
                });
                flpQueue.Controls.Add(emptyCard);
            }
            else
            {
                for (int i = 0; i < _orders.Count; i++)
                {
                    flpQueue.Controls.Add(CreateOrderCard(_orders[i], i + 1));
                }
            }

            flpQueue.ResumeLayout();
        }

        private Control CreateOrderCard(KdsOrderCardDto order, int queuePos)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            Color waitColor = GetWaitColor(order.NgayLap);

            int cardW = S(404);
            int pad = S(16);
            int innerW = cardW - pad * 2;

            var itemFont = CafeTheme.FontBodyBold(10.5f);
            var noteFont = CafeTheme.FontSmall(8.8f);
            var measuredItems = new List<(OrderItemDto Item, int TitleH, int NoteH)>();
            int itemsHeight = 0;

            foreach (var item in order.Items)
            {
                string titleText = $"• {item.TenMon}   x{item.SoLuong}";
                int titleH = Math.Max(S(26), TextRenderer.MeasureText(titleText, itemFont, new Size(innerW, 0), TextFormatFlags.WordBreak).Height + S(4));
                int noteH = 0;
                if (!string.IsNullOrWhiteSpace(item.GhiChu))
                {
                    noteH = Math.Max(S(24), TextRenderer.MeasureText($"   {item.GhiChu}", noteFont, new Size(innerW - S(4), 0), TextFormatFlags.WordBreak).Height + S(4));
                }
                measuredItems.Add((item, titleH, noteH));
                itemsHeight += titleH + noteH + S(6);
            }
            int cardH = Math.Max(S(250), S(156) + itemsHeight);

            var card = new RoundedPanel
            {
                Size = new Size(cardW, cardH),
                Margin = new Padding(0, 0, S(16), S(16)),
                BorderRadius = S(14),
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1.2f,
                TopAccentColor = waitColor,
                TopAccentHeight = S(9)
            };
            _timerCards[order.MaHD] = card;

            var lblHeader = new Label
            {
                Text = $"#{queuePos}  •  {order.TenBan} (Đơn #{order.MaHD})",
                Font = CafeTheme.FontHeading(12f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(pad, S(18)),
                Size = new Size(innerW - S(106), S(30)),
                AutoEllipsis = true
            };

            var lblTimer = new PillBadge
            {
                Text = FormatElapsed(order.NgayLap),
                Font = CafeTheme.FontBodyBold(9.8f),
                FillColor = waitColor,
                Location = new Point(cardW - pad - S(98), S(18)),
                Size = new Size(S(98), S(30))
            };
            _timerLabels[order.MaHD] = lblTimer;

            var lblMeta = new Label
            {
                Text = $"Nhận lúc {order.NgayLap:HH:mm:ss}  •  Khách: {order.TenKH ?? "Khách lẻ"}",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(pad, S(50)),
                Size = new Size(innerW, S(22))
            };

            var divider = new Panel { Location = new Point(pad, S(76)), Size = new Size(innerW, 1), BackColor = CafeTheme.BorderNormal };

            card.Controls.AddRange(new Control[] { lblHeader, lblTimer, lblMeta, divider });

            int iy = S(86);
            foreach (var (item, titleH, noteH) in measuredItems)
            {
                card.Controls.Add(new Label
                {
                    Text = $"• {item.TenMon}   x{item.SoLuong}",
                    Font = itemFont,
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(pad, iy),
                    Size = new Size(innerW, titleH)
                });
                iy += titleH;

                if (noteH > 0)
                {
                    card.Controls.Add(new Label
                    {
                        Text = $"   {item.GhiChu}",
                        Font = noteFont,
                        ForeColor = CafeTheme.CoffeePrimary,
                        Location = new Point(pad + S(2), iy),
                        Size = new Size(innerW - S(2), noteH)
                    });
                    iy += noteH;
                }
                iy += S(6);
            }

            int btnY = cardH - S(56);
            int btnOutW = S(124);
            int btnDoneW = innerW - btnOutW - S(10);

            var btnComplete = new RoundedButton
            {
                Text = "HOÀN THÀNH PHA CHẾ",
                Location = new Point(pad, btnY),
                Size = new Size(btnDoneW, S(42)),
                BorderRadius = S(9),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9.5f)
            };
            btnComplete.Click += async (s, e) => await CompleteOrderAsync(order, btnComplete);

            var btnOut = new RoundedButton
            {
                Text = "BÁO HẾT MÓN",
                Location = new Point(cardW - pad - btnOutW, btnY),
                Size = new Size(btnOutW, S(42)),
                BorderRadius = S(9),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnOut.Click += async (s, e) => await ReportOutOfStockFromCardAsync(order, btnOut);

            card.Controls.AddRange(new Control[] { btnComplete, btnOut });
            return card;
        }

        private async Task CompleteOrderAsync(KdsOrderCardDto order, RoundedButton btn)
        {
            btn.Enabled = false;
            btn.Text = "Đang xử lý...";
            try
            {
                var res = await ApiService.PostAsync<object, OrderStatusChangedEvent>($"api/kds/complete/{order.MaHD}", new { });
                if (!res.Success)
                {
                    MessageBox.Show(res.Message, "Không thể hoàn thành", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    btn.Enabled = true;
                    btn.Text = "HOÀN THÀNH PHA CHẾ";
                    return;
                }

                _completedSessionCount++;
                _orders.RemoveAll(o => o.MaHD == order.MaHD);
                RenderQueue();
            }
            catch
            {
                btn.Enabled = true;
                btn.Text = "HOÀN THÀNH PHA CHẾ";
            }
        }

        private async Task ReportOutOfStockFromCardAsync(KdsOrderCardDto order, RoundedButton btnOut)
        {
            var distinctItems = order.Items
                .GroupBy(i => i.MaMon)
                .Select(g => g.First())
                .ToList();

            if (distinctItems.Count == 0) return;

            int selectedMaMon;
            string selectedTenMon;

            if (distinctItems.Count == 1)
            {
                selectedMaMon = distinctItems[0].MaMon;
                selectedTenMon = distinctItems[0].TenMon;
                var confirm = MessageBox.Show(
                    $"Xác nhận báo hết món '{selectedTenMon}'?\n\n" +
                    "Hệ thống sẽ cập nhật thực đơn sang Hết hàng và gửi cảnh báo xuống Quầy Thu ngân/Quản lý. " +
                    "Đơn hiện tại vẫn được giữ lại để Quầy liên hệ xử lý với khách.",
                    "Xác nhận báo hết món",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }
            else
            {
                using var picker = new FrmPickOutOfStockItem(distinctItems);
                if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedItem == null) return;
                selectedMaMon = picker.SelectedItem.MaMon;
                selectedTenMon = picker.SelectedItem.TenMon;
            }

            btnOut.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<ReportOutOfStockRequest, ItemOutOfStockEvent>(
                    $"api/kds/out-of-stock/{selectedMaMon}",
                    new ReportOutOfStockRequest
                    {
                        MaMon = selectedMaMon,
                        MaNV = AppSession.CurrentUser?.UserId,
                        LyDo = $"Báo hết từ KDS (Đơn #{order.MaHD} - {order.TenBan})"
                    });

                MessageBox.Show(
                    res.Message,
                    res.Success ? "Đã báo hết món" : "Lỗi báo hết món",
                    MessageBoxButtons.OK,
                    res.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            finally
            {
                if (!btnOut.IsDisposed)
                    btnOut.Enabled = true;
            }
        }

        private void HandleConnectionChanged(bool connected, string msg)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                badgeConn.Text = $"● {msg}";
                badgeConn.FillColor = connected ? CafeTheme.SuccessGreen : CafeTheme.WarningAmber;
                badgeConn.Invalidate();
            });
        }

        private void RefreshWaitTimers()
        {
            if (IsDisposed) return;
            lblClock.Text = DateTime.Now.ToString("HH:mm:ss");

            foreach (var order in _orders)
            {
                Color c = GetWaitColor(order.NgayLap);
                if (_timerLabels.TryGetValue(order.MaHD, out var lbl))
                {
                    lbl.Text = FormatElapsed(order.NgayLap);
                    lbl.FillColor = c;
                    lbl.Invalidate();
                }
                if (_timerCards.TryGetValue(order.MaHD, out var card))
                {
                    if (card.TopAccentColor != c)
                    {
                        card.TopAccentColor = c;
                        card.Invalidate();
                    }
                }
            }
        }

        private static Color GetWaitColor(DateTime createdAt)
        {
            double mins = (DateTime.Now - createdAt).TotalMinutes;
            if (mins >= 10) return CafeTheme.DangerRed;
            if (mins >= 5) return CafeTheme.WarningAmber;
            return CafeTheme.SuccessGreen;
        }

        private static string FormatElapsed(DateTime createdAt)
        {
            var elapsed = DateTime.Now - createdAt;
            if (elapsed.TotalSeconds < 0) elapsed = TimeSpan.Zero;
            return $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
        }

        // Dialog chọn nhanh món hết hàng khi đơn có nhiều món
        private sealed class FrmPickOutOfStockItem : Form
        {
            public OrderItemDto? SelectedItem { get; private set; }

            public FrmPickOutOfStockItem(List<OrderItemDto> items)
            {
                DoubleBuffered = true;
                SuspendLayout();

                Text = "Chọn món báo hết hàng";
                ClientSize = new Size(420, 300);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = CafeTheme.CreamBg;
                Font = CafeTheme.FontBody(10f);

                var lbl = new Label
                {
                    Text = "Chọn món cần báo hết hàng tới Quầy & cập nhật Menu:",
                    Font = CafeTheme.FontBodyBold(9.8f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(20, 18),
                    Size = new Size(380, 24)
                };

                var list = new ListBox
                {
                    Location = new Point(20, 48),
                    Size = new Size(380, 172),
                    Font = CafeTheme.FontBody(10.5f),
                    DisplayMember = nameof(OrderItemDto.TenMon)
                };
                foreach (var it in items) list.Items.Add(it);
                if (list.Items.Count > 0) list.SelectedIndex = 0;

                var btnOk = new RoundedButton
                {
                    Text = "Xác nhận báo hết",
                    Location = new Point(20, 236),
                    Size = new Size(210, 42),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48)
                };
                btnOk.Click += (s, e) =>
                {
                    SelectedItem = list.SelectedItem as OrderItemDto;
                    if (SelectedItem != null)
                    {
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                };

                var btnCancel = new RoundedButton
                {
                    Text = "Hủy",
                    Location = new Point(242, 236),
                    Size = new Size(158, 42),
                    NormalColor = CafeTheme.EspressoMid,
                    HoverColor = CafeTheme.CoffeePrimary
                };
                btnCancel.Click += (s, e) => Close();

                Controls.AddRange(new Control[] { lbl, list, btnOk, btnCancel });

                AutoScaleDimensions = new SizeF(96F, 96F);
                AutoScaleMode = AutoScaleMode.Dpi;
                ResumeLayout(false);
                PerformLayout();
            }
        }
    }
}
