using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminReports : UserControl, IAdminRefreshable
    {
        public Task RefreshDataAsync() => LoadReportAsync();
        private DateTimePicker dtpFrom = null!, dtpTo = null!;
        private CheckBox chkTopSelling = null!;
        private Label lblKpiRevenue = null!, lblKpiOrders = null!, lblKpiAvg = null!, lblKpiDiscount = null!;
        private Panel pnlRevenueChart = null!, pnlTopItemsChart = null!;

        private RevenueReportDto? _report;

        public UcAdminReports()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadReportAsync();
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
            Disposed += (s, e) => SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent _)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () => await LoadReportAsync());
        }

        private void BuildUI()
        {
            SuspendLayout();
            Size = new Size(1060, 680);
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "BÁO CÁO DOANH THU & TOP MÓN BÁN CHẠY",
                "UC20 • Tổng hợp từ hóa đơn đã thanh toán (DaThanhToan) và biểu đồ GDI+ chuẩn Espresso–Latte");

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 12, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            // 1. Thanh lọc thời gian
            var filterCard = new RoundedPanel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var btnToday = CreateQuickRangeBtn("Hôm nay", 12, 80);
            btnToday.Click += async (s, e) =>
            {
                dtpFrom.Value = DateTime.Today;
                dtpTo.Value = DateTime.Today;
                await LoadReportAsync();
            };

            var btn7Days = CreateQuickRangeBtn("7 ngày qua", 96, 88);
            btn7Days.Click += async (s, e) =>
            {
                dtpFrom.Value = DateTime.Today.AddDays(-6);
                dtpTo.Value = DateTime.Today;
                await LoadReportAsync();
            };

            var btnMonth = CreateQuickRangeBtn("Tháng này", 188, 84);
            btnMonth.Click += async (s, e) =>
            {
                dtpFrom.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                dtpTo.Value = DateTime.Today;
                await LoadReportAsync();
            };

            filterCard.Controls.Add(new Label
            {
                Text = "Từ:",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(280, 20),
                AutoSize = true
            });
            dtpFrom = new DateTimePicker
            {
                Location = new Point(308, 17),
                Width = 102,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = DateTime.Today.AddDays(-6),
                Font = CafeTheme.FontBody(9.2f)
            };

            filterCard.Controls.Add(new Label
            {
                Text = "Đến:",
                Font = CafeTheme.FontBodyBold(9.2f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(418, 20),
                AutoSize = true
            });
            dtpTo = new DateTimePicker
            {
                Location = new Point(452, 17),
                Width = 102,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = DateTime.Today,
                Font = CafeTheme.FontBody(9.2f)
            };

            chkTopSelling = new CheckBox
            {
                Text = "Lọc Top món bán chạy",
                Checked = true,
                Location = new Point(562, 19),
                AutoSize = true,
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = CafeTheme.CoffeePrimary
            };
            chkTopSelling.CheckedChanged += (s, e) => pnlTopItemsChart.Invalidate();

            var btnApplyHost = new Panel
            {
                Dock = DockStyle.Right,
                Width = 128,
                Padding = new Padding(0, 12, 12, 12),
                BackColor = Color.Transparent
            };
            var btnApply = new RoundedButton
            {
                Text = "Xem báo cáo",
                Dock = DockStyle.Fill,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover
            };
            btnApply.Click += async (s, e) => await LoadReportAsync();
            btnApplyHost.Controls.Add(btnApply);

            filterCard.Controls.AddRange(new Control[] { btnToday, btn7Days, btnMonth, dtpFrom, dtpTo, chkTopSelling, btnApplyHost });

            // 2. Hàng 4 thẻ KPI
            var kpiWrap = new Panel { Dock = DockStyle.Top, Height = 112, Padding = new Padding(0, 12, 0, 10), BackColor = Color.Transparent };
            var kpiGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            for (int i = 0; i < 4; i++)
                kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            kpiGrid.Controls.Add(CreateKpiCard("TỔNG DOANH THU", "0 đ", CafeTheme.SuccessGreen, out lblKpiRevenue, 0), 0, 0);
            kpiGrid.Controls.Add(CreateKpiCard("SỐ HÓA ĐƠN ĐÃ TT", "0", CafeTheme.InfoBlue, out lblKpiOrders, 1), 1, 0);
            kpiGrid.Controls.Add(CreateKpiCard("GIÁ TRỊ TB / ĐƠN", "0 đ", CafeTheme.CaramelAccent, out lblKpiAvg, 2), 2, 0);
            kpiGrid.Controls.Add(CreateKpiCard("TỔNG TIỀN GIẢM GIÁ", "0 đ", CafeTheme.WarningAmber, out lblKpiDiscount, 3), 3, 0);
            kpiWrap.Controls.Add(kpiGrid);

            // 3. Khu vực 2 Biểu đồ GDI+
            var chartGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            chartGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56f));
            chartGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44f));

            var leftChartCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 8, 0),
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            leftChartCard.Controls.Add(new Label
            {
                Text = "BIỂU ĐỒ CỘT DOANH THU THEO NGÀY",
                Dock = DockStyle.Top,
                Height = 28,
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.EspressoDark
            });
            pnlRevenueChart = new DoubleBufferedChartPanel { Dock = DockStyle.Fill, BackColor = Color.White };
            pnlRevenueChart.Paint += PnlRevenueChart_Paint;
            pnlRevenueChart.Resize += (s, e) => pnlRevenueChart.Invalidate();
            leftChartCard.Controls.Add(pnlRevenueChart);
            pnlRevenueChart.BringToFront();

            var rightChartCard = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 0, 0, 0),
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };
            rightChartCard.Controls.Add(new Label
            {
                Text = "TOP 10 MÓN BÁN CHẠY NHẤT",
                Dock = DockStyle.Top,
                Height = 28,
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.EspressoDark
            });
            pnlTopItemsChart = new DoubleBufferedChartPanel { Dock = DockStyle.Fill, BackColor = Color.White };
            pnlTopItemsChart.Paint += PnlTopItemsChart_Paint;
            pnlTopItemsChart.Resize += (s, e) => pnlTopItemsChart.Invalidate();
            rightChartCard.Controls.Add(pnlTopItemsChart);
            pnlTopItemsChart.BringToFront();

            chartGrid.Controls.Add(leftChartCard, 0, 0);
            chartGrid.Controls.Add(rightChartCard, 1, 0);

            body.Controls.Add(chartGrid);
            body.Controls.Add(kpiWrap);
            body.Controls.Add(filterCard);

            Controls.Add(body);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private static RoundedButton CreateQuickRangeBtn(string text, int x, int width) => new()
        {
            Text = text,
            Location = new Point(x, 14),
            Size = new Size(width, 34),
            BorderRadius = 8,
            Font = CafeTheme.FontBodyBold(8.8f),
            NormalColor = CafeTheme.CreamBg,
            HoverColor = Color.FromArgb(236, 228, 218),
            ForeColor = CafeTheme.EspressoDark,
            BorderColor = CafeTheme.BorderNormal,
            BorderThickness = 1f
        };

        private static RoundedPanel CreateKpiCard(string title, string initialVal, Color accent, out Label valueLabel, int index)
        {
            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(index == 0 ? 0 : 6, 0, index == 3 ? 0 : 6, 0),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var stripe = new Panel
            {
                Dock = DockStyle.Left,
                Width = 6,
                BackColor = accent
            };

            var lblTitle = new Label
            {
                Text = title,
                Font = CafeTheme.FontSmall(8.5f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(16, 14),
                AutoSize = true
            };

            valueLabel = new Label
            {
                Text = initialVal,
                Font = CafeTheme.FontHeading(14.5f),
                ForeColor = accent,
                Location = new Point(16, 38),
                Size = new Size(card.Width - 24, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            card.Controls.Add(valueLabel);
            card.Controls.Add(lblTitle);
            card.Controls.Add(stripe);
            return card;
        }

        private async Task LoadReportAsync()
        {
            if (dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                MessageBox.Show("Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.", "Khoảng thời gian không hợp lệ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string fromStr = dtpFrom.Value.ToString("yyyy-MM-dd");
            string toStr = dtpTo.Value.ToString("yyyy-MM-dd");

            var res = await ApiService.GetAsync<RevenueReportDto>($"api/reports/revenue?from={fromStr}&to={toStr}");
            if (!res.Success || res.Data == null)
            {
                MessageBox.Show(res.Message, "Không thể tải báo cáo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _report = res.Data;
            lblKpiRevenue.Text = $"{_report.TongDoanhThu:N0} đ";
            lblKpiOrders.Text = $"{_report.TongSoDon:N0} đơn";
            lblKpiAvg.Text = $"{_report.GiaTriTrungBinh:N0} đ";
            lblKpiDiscount.Text = $"{_report.TongTienGiam:N0} đ";

            pnlRevenueChart.Invalidate();
            pnlTopItemsChart.Invalidate();
        }

        private void PnlRevenueChart_Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            var points = _report?.DailyRevenues ?? new List<DailyRevenuePoint>();
            if (points.Count == 0 || points.All(p => p.Revenue <= 0))
            {
                DrawEmptyState(g, pnlRevenueChart.ClientRectangle, "Chưa có hóa đơn đã thanh toán trong khoảng thời gian này.");
                return;
            }

            int w = pnlRevenueChart.Width;
            int h = pnlRevenueChart.Height;
            int leftPad = 68;
            int rightPad = 18;
            int topPad = 24;
            int bottomPad = 42;

            var plot = new Rectangle(leftPad, topPad, Math.Max(40, w - leftPad - rightPad), Math.Max(40, h - topPad - bottomPad));
            decimal maxVal = Math.Max(10000m, points.Max(p => p.Revenue));
            // Làm tròn lên cho trục Y dễ đọc
            decimal stepUnit = maxVal <= 100_000m ? 25_000m : maxVal <= 500_000m ? 100_000m : maxVal <= 2_000_000m ? 500_000m : 1_000_000m;
            decimal axisMax = Math.Ceiling(maxVal / stepUnit) * stepUnit;

            using var gridPen = new Pen(Color.FromArgb(236, 229, 222), 1f) { DashStyle = DashStyle.Dash };
            using var axisPen = new Pen(CafeTheme.BorderNormal, 1.5f);
            using var labelBrush = new SolidBrush(CafeTheme.TextSecondary);
            using var axisFont = CafeTheme.FontSmall(8f);
            using var valFont = new Font("Segoe UI Semibold", 7.8f, FontStyle.Bold);

            // Đường lưới ngang và nhãn trục Y (4 mức)
            const int ticks = 4;
            for (int i = 0; i <= ticks; i++)
            {
                float y = plot.Bottom - (plot.Height * i / (float)ticks);
                g.DrawLine(i == 0 ? axisPen : gridPen, plot.Left, y, plot.Right, y);

                decimal val = axisMax * i / ticks;
                string txt = val >= 1_000_000m ? $"{val / 1_000_000m:0.##}M" : val >= 1_000m ? $"{val / 1_000m:0.#}k" : "0";
                var sz = g.MeasureString(txt, axisFont);
                g.DrawString(txt, axisFont, labelBrush, plot.Left - sz.Width - 6, y - sz.Height / 2f);
            }

            // Vẽ các cột doanh thu
            int count = points.Count;
            float slotW = plot.Width / (float)count;
            float barW = Math.Clamp(slotW * 0.58f, 10f, 44f);

            int labelStep = count > 14 ? (int)Math.Ceiling(count / 10.0) : 1;

            for (int i = 0; i < count; i++)
            {
                var pt = points[i];
                float cx = plot.Left + slotW * i + slotW / 2f;
                float barH = axisMax > 0 ? (float)(pt.Revenue / axisMax) * plot.Height : 0f;
                float barX = cx - barW / 2f;
                float barY = plot.Bottom - barH;

                if (barH >= 2f)
                {
                    var barRect = new Rectangle((int)Math.Round(barX), (int)Math.Round(barY), (int)Math.Round(barW), (int)Math.Round(barH));
                    int radius = Math.Min(6, Math.Min(barRect.Width, barRect.Height) / 2);
                    using var barPath = CafeTheme.CreateRoundedPath(barRect, radius);
                    using var grad = new LinearGradientBrush(
                        barRect,
                        CafeTheme.CaramelAccent,
                        CafeTheme.CoffeePrimary,
                        LinearGradientMode.Vertical);
                    g.FillPath(grad, barPath);

                    if (count <= 16 && pt.Revenue > 0)
                    {
                        string valText = pt.Revenue >= 1_000_000m
                            ? $"{pt.Revenue / 1_000_000m:0.#}M"
                            : $"{pt.Revenue / 1_000m:0}k";
                        var vsz = g.MeasureString(valText, valFont);
                        using var valBrush = new SolidBrush(CafeTheme.EspressoDark);
                        g.DrawString(valText, valFont, valBrush, cx - vsz.Width / 2f, barY - vsz.Height - 2);
                    }
                }

                if (i % labelStep == 0 || i == count - 1)
                {
                    var lsz = g.MeasureString(pt.Label, axisFont);
                    g.DrawString(pt.Label, axisFont, labelBrush, cx - lsz.Width / 2f, plot.Bottom + 6);
                }
            }
        }

        private void PnlTopItemsChart_Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);

            if (!chkTopSelling.Checked)
            {
                DrawEmptyState(g, pnlTopItemsChart.ClientRectangle, "Bật 'Lọc Top món bán chạy' ở thanh bộ lọc để xem xếp hạng.");
                return;
            }

            var items = _report?.TopSellingItems ?? new List<TopSellingItemDto>();
            if (items.Count == 0)
            {
                DrawEmptyState(g, pnlTopItemsChart.ClientRectangle, "Chưa có dữ liệu món bán ra trong khoảng thời gian này.");
                return;
            }

            int maxQty = Math.Max(1, items.Max(x => x.TongSoLuong));
            int padX = 8;
            int topY = 10;
            int rowCount = Math.Min(10, items.Count);
            int availH = Math.Max(180, pnlTopItemsChart.Height - topY - 10);
            int rowH = Math.Min(42, Math.Max(28, availH / rowCount));
            int barAreaStart = Math.Clamp((int)(pnlTopItemsChart.Width * 0.34), 120, 175);
            int statW = 112;
            int barMaxW = Math.Max(50, pnlTopItemsChart.Width - barAreaStart - statW - 12);

            Color[] palette =
            {
                CafeTheme.CoffeePrimary,
                CafeTheme.CaramelAccent,
                CafeTheme.SuccessGreen,
                CafeTheme.InfoBlue,
                CafeTheme.EspressoMid
            };

            using var nameFont = CafeTheme.FontBodyBold(8.8f);
            using var statFont = CafeTheme.FontSmall(8.5f);
            using var nameBrush = new SolidBrush(CafeTheme.TextPrimary);
            using var statBrush = new SolidBrush(CafeTheme.TextSecondary);
            using var trackBrush = new SolidBrush(CafeTheme.CreamBg);

            for (int i = 0; i < rowCount; i++)
            {
                var item = items[i];
                int y = topY + i * rowH;

                string label = $"#{i + 1} {item.TenMon}";
                var nameRect = new RectangleF(padX, y + 4, barAreaStart - padX - 8, rowH - 8);
                using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center };
                g.DrawString(label, nameFont, nameBrush, nameRect, sf);

                int barH = Math.Min(18, rowH - 12);
                int barY = y + (rowH - barH) / 2;
                var trackRect = new Rectangle(barAreaStart, barY, barMaxW, barH);
                using var trackPath = CafeTheme.CreateRoundedPath(trackRect, 5);
                g.FillPath(trackBrush, trackPath);

                int fillW = Math.Max(8, (int)Math.Round((item.TongSoLuong / (double)maxQty) * barMaxW));
                var fillRect = new Rectangle(barAreaStart, barY, fillW, barH);
                using var fillPath = CafeTheme.CreateRoundedPath(fillRect, 5);
                using var fillBrush = new SolidBrush(palette[i % palette.Length]);
                g.FillPath(fillBrush, fillPath);

                string stat = $"{item.TongSoLuong} ly • {item.DoanhThuMon / 1000m:0.#}k";
                var statRect = new RectangleF(barAreaStart + barMaxW + 8, y + 4, statW, rowH - 8);
                g.DrawString(stat, statFont, statBrush, statRect, new StringFormat { LineAlignment = StringAlignment.Center });
            }
        }

        private static void DrawEmptyState(Graphics g, Rectangle bounds, string message)
        {
            using var font = CafeTheme.FontBody(10f);
            using var brush = new SolidBrush(CafeTheme.TextSecondary);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(message, font, brush, bounds, sf);
        }

        private sealed class DoubleBufferedChartPanel : Panel
        {
            public DoubleBufferedChartPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }
    }
}

