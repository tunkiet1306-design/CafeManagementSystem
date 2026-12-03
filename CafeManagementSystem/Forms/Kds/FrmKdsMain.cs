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
        private readonly Dictionary<int, Label> _timerLabels = new();
        private readonly Dictionary<int, Panel> _timerStrips = new();

        public FrmKdsMain()
        {
            DoubleBuffered = true;
            BuildUI();

            Load += async (s, e) => await LoadQueueAsync();
            SignalRService.OnOrderPushedToKds += HandleOrderPushed;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;

            FormClosed += (s, e) =>
            {
                SignalRService.OnOrderPushedToKds -= HandleOrderPushed;
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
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

            lblClock = new Label
            {
                Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy"),
                Font = CafeTheme.FontBodyBold(10.5f),
                ForeColor = Color.FromArgb(235, 225, 215),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(820, 22),
                Size = new Size(220, 30)
            };

            var btnRefresh = new RoundedButton
            {
                Text = "Làm mới",
                Size = new Size(110, 40),
                NormalColor = CafeTheme.EspressoMid,
                HoverColor = CafeTheme.CoffeePrimary,
                BorderColor = CafeTheme.CaramelAccent,
                BorderThickness = 1f,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(1062, 18)
            };
            btnRefresh.Click += async (s, e) => await LoadQueueAsync();

            var btnLogout = new RoundedButton
            {
                Text = "Đăng xuất",
                Size = new Size(112, 40),
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 48, 48),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(1184, 18)
            };
            btnLogout.Click += (s, e) => Close();

            header.Controls.AddRange(new Control[] { lblTitle, lblUser, lblClock, btnRefresh, btnLogout });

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
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(880, 12),
                Size = new Size(412, 26)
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
                    SystemSounds.Beep.Play();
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
                    var existing = _orders.FirstOrDefault(x => x.MaHD == evt.MaHD);
                    if (existing == null || existing.MaBan != evt.MaBan)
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
            _timerStrips.Clear();

            lblQueueCount.Text = $"Đơn đang chờ pha chế: {_orders.Count} đơn";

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
            Color waitColor = GetWaitColor(order.NgayLap);

            var itemFont = CafeTheme.FontBodyBold(10.5f);
            var noteFont = CafeTheme.FontSmall(8.8f);
            var measuredItems = new List<(OrderItemDto Item, int TitleH, int NoteH)>();
            int itemsHeight = 0;

            foreach (var item in order.Items)
            {
                string titleText = $"• {item.TenMon}   x{item.SoLuong}";
                int titleH = Math.Max(24, TextRenderer.MeasureText(titleText, itemFont, new Size(364, 0), TextFormatFlags.WordBreak).Height + 4);
                int noteH = 0;
                if (!string.IsNullOrWhiteSpace(item.GhiChu))
                {
                    noteH = Math.Max(22, TextRenderer.MeasureText($"   {item.GhiChu}", noteFont, new Size(362, 0), TextFormatFlags.WordBreak).Height + 4);
                }
                measuredItems.Add((item, titleH, noteH));
                itemsHeight += titleH + noteH + 6;
            }
            int cardH = Math.Max(240, 146 + itemsHeight);

            var card = new RoundedPanel
            {
                Size = new Size(396, cardH),
                Margin = new Padding(0, 0, 16, 16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1.2f
            };

            // Dải màu trên cùng thể hiện thời gian chờ
            var strip = new Panel { Location = new Point(0, 0), Size = new Size(396, 8), BackColor = waitColor };
            _timerStrips[order.MaHD] = strip;

            var lblHeader = new Label
            {
                Text = $"#{queuePos}  •  {order.TenBan} (Đơn #{order.MaHD})",
                Font = CafeTheme.FontHeading(12.5f),
                ForeColor = CafeTheme.EspressoDark,
                Location = new Point(16, 16),
                Size = new Size(256, 28)
            };

            var lblTimer = new Label
            {
                Text = FormatElapsed(order.NgayLap),
                Font = CafeTheme.FontBodyBold(10f),
                ForeColor = Color.White,
                BackColor = waitColor,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(282, 16),
                Size = new Size(98, 28)
            };
            _timerLabels[order.MaHD] = lblTimer;

            var lblMeta = new Label
            {
                Text = $"Nhận lúc {order.NgayLap:HH:mm:ss}  •  Khách: {order.TenKH ?? "Khách lẻ"}",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(16, 46),
                Size = new Size(364, 20)
            };

            var divider = new Panel { Location = new Point(16, 72), Size = new Size(364, 1), BackColor = CafeTheme.BorderNormal };

            card.Controls.AddRange(new Control[] { strip, lblHeader, lblTimer, lblMeta, divider });

            // Danh sách từng món (tự giãn chiều cao theo độ dài topping/ghi chú)
            int iy = 82;
            foreach (var (item, titleH, noteH) in measuredItems)
            {
                card.Controls.Add(new Label
                {
                    Text = $"• {item.TenMon}   x{item.SoLuong}",
                    Font = itemFont,
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(16, iy),
                    Size = new Size(364, titleH)
                });
                iy += titleH;

                if (noteH > 0)
                {
                    card.Controls.Add(new Label
                    {
                        Text = $"   {item.GhiChu}",
                        Font = noteFont,
                        ForeColor = CafeTheme.CoffeePrimary,
                        Location = new Point(18, iy),
                        Size = new Size(362, noteH)
                    });
                    iy += noteH;
                }
                iy += 6;
            }

            // Nút hành động dưới đáy thẻ
            var btnComplete = new RoundedButton
            {
                Text = "HOÀN THÀNH PHA CHẾ",
                Location = new Point(16, cardH - 54),
                Size = new Size(236, 40),
                BorderRadius = 9,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9.5f)
            };
            btnComplete.Click += async (s, e) => await CompleteOrderAsync(order, btnComplete);

            var btnOut = new RoundedButton
            {
                Text = "BÁO HẾT MÓN",
                Location = new Point(260, cardH - 54),
                Size = new Size(120, 40),
                BorderRadius = 9,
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

        private void RefreshWaitTimers()
        {
            if (IsDisposed) return;
            lblClock.Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy");

            foreach (var order in _orders)
            {
                Color c = GetWaitColor(order.NgayLap);
                if (_timerLabels.TryGetValue(order.MaHD, out var lbl))
                {
                    lbl.Text = FormatElapsed(order.NgayLap);
                    lbl.BackColor = c;
                }
                if (_timerStrips.TryGetValue(order.MaHD, out var strip))
                {
                    strip.BackColor = c;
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
