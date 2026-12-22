using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;
using System.Drawing.Drawing2D;
using System.Text;

namespace CafeManagementSystem.Forms.Admin
{
    public class UcAdminReports : UserControl
    {
        private DateTimePicker dtpFrom = null!, dtpTo = null!;
        private ComboBox cboShiftFilter = null!;
        private CheckBox chkTopSelling = null!;
        private CheckBox chkDonutMode = null!;
        private RoundedButton btnViewCharts = null!, btnViewInvoices = null!, btnViewPayroll = null!;
        private Label lblKpiRevenue = null!, lblKpiOrders = null!, lblKpiOrdersSub = null!;
        private Label lblKpiCogs = null!, lblKpiCogsSub = null!, lblKpiGrossProfit = null!;
        private Label lblKpiPayroll = null!, lblKpiNetProfit = null!, lblKpiNetSub = null!;
        private Label lblPayrollSummary = null!;
        private Panel pnlRevenueChart = null!, pnlTopItemsChart = null!;
        private Panel pnlChartsHost = null!, pnlInvoicesHost = null!, pnlPayrollHost = null!;
        private DataGridView dgvInvoices = null!, dgvPayroll = null!;
        private int _activeTab = 0; // 0: Charts, 1: Invoices, 2: Payroll

        private RevenueReportDto? _report;

        public UcAdminReports()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await LoadReportAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "BÁO CÁO DOANH THU, GIÁ VỐN (COGS) & LỢI NHUẬN RÒNG",
                "Thống kê doanh thu theo ca làm việc, giá vốn nguyên liệu (Size L 1.3x + Topping), lương nhân viên và lợi nhuận ròng");

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 16, 18, 0),
                BackColor = Color.Transparent,
                WrapContents = false
            };

            btnViewPayroll = AdminUiHelper.CreateTabButton("3. Lương nhân viên", false);
            btnViewPayroll.Size = new Size(166, 36);
            btnViewPayroll.AutoEllipsis = true;
            btnViewPayroll.Margin = new Padding(6, 0, 0, 0);
            btnViewPayroll.Click += (s, e) => SwitchView(2);

            btnViewInvoices = AdminUiHelper.CreateTabButton("2. Hóa đơn chi tiết", false);
            btnViewInvoices.Size = new Size(166, 36);
            btnViewInvoices.AutoEllipsis = true;
            btnViewInvoices.Margin = new Padding(6, 0, 0, 0);
            btnViewInvoices.Click += (s, e) => SwitchView(1);

            btnViewCharts = AdminUiHelper.CreateTabButton("1. Biểu đồ thống kê", true);
            btnViewCharts.Size = new Size(166, 36);
            btnViewCharts.AutoEllipsis = true;
            btnViewCharts.Margin = new Padding(0);
            btnViewCharts.Click += (s, e) => SwitchView(0);

            hdrRight.Controls.Add(btnViewPayroll);
            hdrRight.Controls.Add(btnViewInvoices);
            hdrRight.Controls.Add(btnViewCharts);
            header.Controls.Add(hdrRight);

            var headerLabels = header.Controls.OfType<Label>().ToList();
            foreach (var lbl in headerLabels)
            {
                lbl.Height = Math.Max(22, lbl.PreferredHeight);
                lbl.AutoSize = false;
                lbl.AutoEllipsis = true;
            }
            void LayoutHeaderLabels()
            {
                int maxW = Math.Max(180, header.ClientSize.Width - hdrRight.Width - 36);
                foreach (var lbl in headerLabels)
                    lbl.Width = maxW;
            }
            header.Layout += (s, e) => LayoutHeaderLabels();
            header.Resize += (s, e) => LayoutHeaderLabels();

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 12, 18, 18),
                BackColor = CafeTheme.CreamBg
            };

            // 1. Thanh lọc thời gian (FlowLayoutPanel tránh bị tràn mép phải)
            var filterCard = new RoundedPanel
            {
                Dock = DockStyle.Top,
                Height = 64,
                Padding = new Padding(12, 10, 12, 10),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal
            };

            var flpFilter = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                WrapContents = false,
                AutoScroll = true
            };

            var btnToday = CreateQuickRangeBtn("Hôm nay");
            btnToday.Click += async (s, e) =>
            {
                dtpFrom.Value = DateTime.Today;
                dtpTo.Value = DateTime.Today;
                await LoadReportAsync();
            };

            var btn7Days = CreateQuickRangeBtn("7 ngày qua");
            btn7Days.Width = 96;
            btn7Days.Click += async (s, e) =>
            {
                dtpFrom.Value = DateTime.Today.AddDays(-6);
                dtpTo.Value = DateTime.Today;
                await LoadReportAsync();
            };

            var btnMonth = CreateQuickRangeBtn("Tháng này");
            btnMonth.Width = 92;
            btnMonth.Click += async (s, e) =>
            {
                dtpFrom.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                dtpTo.Value = DateTime.Today;
                await LoadReportAsync();
            };

            dtpFrom = new DateTimePicker
            {
                Width = 114,
                Margin = new Padding(4, 7, 6, 0),
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = DateTime.Today.AddDays(-6),
                Font = CafeTheme.FontBody(9.5f)
            };

            dtpTo = new DateTimePicker
            {
                Width = 108,
                Margin = new Padding(4, 7, 8, 0),
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "dd/MM/yyyy",
                Value = DateTime.Today,
                Font = CafeTheme.FontBody(9.5f)
            };

            cboShiftFilter = new ComboBox
            {
                Width = 132,
                Margin = new Padding(2, 6, 8, 0),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = CafeTheme.FontBody(9.2f),
                BackColor = CafeTheme.SoftInputBg,
                ForeColor = CafeTheme.TextPrimary,
                FlatStyle = FlatStyle.Flat
            };
            cboShiftFilter.Items.AddRange(new object[]
            {
                "Tất cả ca",
                "Ca Sáng",
                "Ca Trưa",
                "Ca Chiều",
                "Ca Tối"
            });
            cboShiftFilter.SelectedIndex = 0;
            cboShiftFilter.SelectedIndexChanged += async (s, e) => await LoadReportAsync();

            chkTopSelling = new CheckBox
            {
                Text = "Lọc Top món",
                Checked = true,
                AutoSize = true,
                Margin = new Padding(4, 9, 8, 0),
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = CafeTheme.CoffeePrimary
            };
            chkTopSelling.CheckedChanged += (s, e) => pnlTopItemsChart.Invalidate();

            chkDonutMode = new CheckBox
            {
                Text = "Biểu đồ tròn",
                Checked = false,
                AutoSize = true,
                Margin = new Padding(0, 9, 10, 0),
                Font = CafeTheme.FontBodyBold(9f),
                ForeColor = CafeTheme.InfoBlue
            };
            chkDonutMode.CheckedChanged += (s, e) => pnlTopItemsChart.Invalidate();

            var btnApply = new RoundedButton
            {
                Text = "Thống kê",
                Size = new Size(96, 36),
                Margin = new Padding(4, 2, 6, 0),
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnApply.Click += async (s, e) => await LoadReportAsync();

            var btnExportCsv = new RoundedButton
            {
                Text = "Xuất CSV",
                Size = new Size(88, 36),
                Margin = new Padding(0, 2, 0, 0),
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnExportCsv.Click += BtnExportCsv_Click;

            flpFilter.Controls.AddRange(new Control[]
            {
                btnToday, btn7Days, btnMonth,
                new Label { Text = "Từ:", AutoSize = true, Margin = new Padding(6, 10, 2, 0), Font = CafeTheme.FontBodyBold(9f), ForeColor = CafeTheme.TextSecondary },
                dtpFrom,
                new Label { Text = "Đến:", AutoSize = true, Margin = new Padding(2, 10, 2, 0), Font = CafeTheme.FontBodyBold(9f), ForeColor = CafeTheme.TextSecondary },
                dtpTo,
                new Label { Text = "Ca:", AutoSize = true, Margin = new Padding(2, 10, 2, 0), Font = CafeTheme.FontBodyBold(9f), ForeColor = CafeTheme.TextSecondary },
                cboShiftFilter,
                chkTopSelling, chkDonutMode, btnApply, btnExportCsv
            });
            filterCard.Controls.Add(flpFilter);

            // 2. Hàng 6 thẻ KPI (Doanh thu, Đơn/TB, Giá vốn NL COGS, Lợi nhuận gộp, Lương & Thưởng NV, Lợi nhuận ròng)
            var kpiWrap = new Panel { Dock = DockStyle.Top, Height = 114, Padding = new Padding(0, 12, 0, 10), BackColor = Color.Transparent };
            var kpiGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 6,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            for (int i = 0; i < 6; i++)
                kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6f));

            kpiGrid.Controls.Add(CreateKpiCard("TỔNG DOANH THU", "0 đ", "Thực thu sau giảm giá", CafeTheme.SuccessGreen, out lblKpiRevenue, out _, 0, 6), 0, 0);
            kpiGrid.Controls.Add(CreateKpiCard("ĐƠN HÀNG / TB ĐƠN", "0 đơn", "TB: 0 đ / đơn", CafeTheme.InfoBlue, out lblKpiOrders, out lblKpiOrdersSub, 1, 6), 1, 0);
            kpiGrid.Controls.Add(CreateKpiCard("GIÁ VỐN NL (COGS)", "0 đ", "0% doanh thu", CafeTheme.WarningAmber, out lblKpiCogs, out lblKpiCogsSub, 2, 6), 2, 0);
            kpiGrid.Controls.Add(CreateKpiCard("LỢI NHUẬN GỘP", "0 đ", "Doanh thu − Giá vốn", CafeTheme.CaramelAccent, out lblKpiGrossProfit, out _, 3, 6), 3, 0);
            kpiGrid.Controls.Add(CreateKpiCard("LƯƠNG & THƯỞNG NV", "0 đ", "Theo giờ làm thực tế", CafeTheme.DangerRed, out lblKpiPayroll, out _, 4, 6), 4, 0);
            kpiGrid.Controls.Add(CreateKpiCard("LỢI NHUẬN RÒNG", "0 đ", "DT − COGS − Lương", CafeTheme.CoffeePrimary, out lblKpiNetProfit, out lblKpiNetSub, 5, 6), 5, 0);
            kpiWrap.Controls.Add(kpiGrid);

            // 3A. Khu vực 2 Biểu đồ GDI+
            pnlChartsHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            var chartGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            chartGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
            chartGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));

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
                Text = "TOP MÓN BÁN CHẠY NHẤT (THANH NGANG / BIỂU ĐỒ TRÒN)",
                Dock = DockStyle.Top,
                Height = 28,
                Font = CafeTheme.FontSubHeading(10f),
                ForeColor = CafeTheme.EspressoDark
            });
            pnlTopItemsChart = new DoubleBufferedChartPanel { Dock = DockStyle.Fill, BackColor = Color.White };
            pnlTopItemsChart.Paint += PnlTopItemsChart_Paint;
            pnlTopItemsChart.Resize += (s, e) => pnlTopItemsChart.Invalidate();
            rightChartCard.Controls.Add(pnlTopItemsChart);
            pnlTopItemsChart.BringToFront();

            chartGrid.Controls.Add(leftChartCard, 0, 0);
            chartGrid.Controls.Add(rightChartCard, 1, 0);
            pnlChartsHost.Controls.Add(chartGrid);

            // 3B. Bảng danh sách hóa đơn chi tiết (UC17 bước 6)
            pnlInvoicesHost = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                Visible = false
            };
            pnlInvoicesHost.Controls.Add(new Label
            {
                Text = "DANH SÁCH HÓA ĐƠN ĐÃ THANH TOÁN TRONG KỲ",
                Dock = DockStyle.Top,
                Height = 30,
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.EspressoDark
            });

            dgvInvoices = AdminUiHelper.CreateFlatGrid();
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaHD", HeaderText = "Mã HĐ", FillWeight = 10 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "NgayLap", HeaderText = "Thời gian", FillWeight = 18 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "TenBan", HeaderText = "Bàn", FillWeight = 10 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "KhachHang", HeaderText = "Khách hàng", FillWeight = 18 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "ThuNgan", HeaderText = "Thu ngân", FillWeight = 16 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "PhuongThuc", HeaderText = "TT", FillWeight = 10 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "TienGiam", HeaderText = "Giảm giá", FillWeight = 12 });
            dgvInvoices.Columns.Add(new DataGridViewTextBoxColumn { Name = "ThucThu", HeaderText = "Thực thu", FillWeight = 14 });
            pnlInvoicesHost.Controls.Add(dgvInvoices);
            dgvInvoices.BringToFront();

            // 3C. Bảng tính tiền lương nhân viên theo ca
            pnlPayrollHost = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                BorderRadius = 14,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                Visible = false
            };

            var payrollTop = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.Transparent };
            payrollTop.Controls.Add(new Label
            {
                Text = "BẢNG TÍNH TIỀN LƯƠNG NHÂN VIÊN THEO CA LÀM VIỆC",
                Location = new Point(0, 0),
                AutoSize = true,
                Font = CafeTheme.FontSubHeading(10.5f),
                ForeColor = CafeTheme.EspressoDark
            });
            lblPayrollSummary = new Label
            {
                Text = "Lương được tính theo thời gian làm việc thực tế trong khung giờ ca (check-in/check-out × đơn giá/giờ, làm tròn đến 1.000 đ). Dữ liệu đi sớm/trễ dùng tham khảo xét thưởng.",
                Location = new Point(0, 26),
                AutoSize = true,
                Font = CafeTheme.FontSmall(8.6f),
                ForeColor = CafeTheme.InfoBlue
            };
            payrollTop.Controls.Add(lblPayrollSummary);

            dgvPayroll = AdminUiHelper.CreateFlatGrid();
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaNV", HeaderText = "Mã", FillWeight = 6 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "HoTen", HeaderText = "Họ tên nhân viên", FillWeight = 18 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "ChucVu", HeaderText = "Chức vụ", FillWeight = 11 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "LuongTheoGio", HeaderText = "Lương/giờ", FillWeight = 11 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "SoCaLam", HeaderText = "Số ca", FillWeight = 7 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "TongGioLam", HeaderText = "Tổng giờ làm", FillWeight = 12 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "DungGio", HeaderText = "Đúng giờ / Sớm", FillWeight = 11 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "DiTre", HeaderText = "Đi trễ (TK)", FillWeight = 9 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "TongLuongCa", HeaderText = "Lương giờ thực tế", FillWeight = 14 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "TongThuong", HeaderText = "Thưởng", FillWeight = 10 });
            dgvPayroll.Columns.Add(new DataGridViewTextBoxColumn { Name = "TongThucLanh", HeaderText = "Tổng thực lãnh", FillWeight = 14 });
            dgvPayroll.CellFormatting += DgvPayroll_CellFormatting;

            pnlPayrollHost.Controls.Add(dgvPayroll);
            pnlPayrollHost.Controls.Add(payrollTop);
            dgvPayroll.BringToFront();

            var contentStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            contentStack.Controls.Add(pnlChartsHost);
            contentStack.Controls.Add(pnlInvoicesHost);
            contentStack.Controls.Add(pnlPayrollHost);

            body.Controls.Add(contentStack);
            body.Controls.Add(kpiWrap);
            body.Controls.Add(filterCard);

            Controls.Add(body);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void SwitchView(int tabIndex)
        {
            _activeTab = tabIndex;
            pnlChartsHost.Visible = tabIndex == 0;
            pnlInvoicesHost.Visible = tabIndex == 1;
            pnlPayrollHost.Visible = tabIndex == 2;
            AdminUiHelper.SetTabButtonState(btnViewCharts, tabIndex == 0);
            AdminUiHelper.SetTabButtonState(btnViewInvoices, tabIndex == 1);
            AdminUiHelper.SetTabButtonState(btnViewPayroll, tabIndex == 2);
        }

        private void DgvPayroll_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            string col = dgvPayroll.Columns[e.ColumnIndex].Name;
            if (col == "TongThucLanh")
            {
                e.CellStyle!.ForeColor = CafeTheme.SuccessGreen;
                e.CellStyle.Font = CafeTheme.FontBodyBold(9.4f);
            }
            else if (col == "DiTre" && e.Value != null && int.TryParse(e.Value.ToString(), out int late) && late > 0)
            {
                e.CellStyle!.ForeColor = CafeTheme.DangerRed;
                e.CellStyle.Font = CafeTheme.FontBodyBold(9f);
            }
        }

        private static RoundedButton CreateQuickRangeBtn(string text) => new()
        {
            Text = text,
            Size = new Size(82, 34),
            Margin = new Padding(0, 3, 6, 0),
            BorderRadius = 8,
            Font = CafeTheme.FontBodyBold(8.6f),
            NormalColor = CafeTheme.CreamBg,
            HoverColor = Color.FromArgb(236, 228, 218),
            ForeColor = CafeTheme.EspressoDark,
            BorderColor = CafeTheme.BorderNormal,
            BorderThickness = 1f
        };

        private static RoundedPanel CreateKpiCard(
            string title,
            string initialVal,
            string initialSub,
            Color accent,
            out Label valueLabel,
            out Label subLabel,
            int index,
            int totalCount = 6)
        {
            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(index == 0 ? 0 : 4, 0, index == totalCount - 1 ? 0 : 4, 0),
                BorderRadius = 12,
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                TopAccentColor = accent,
                TopAccentHeight = 4
            };

            var lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 7.6f, FontStyle.Bold),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(12, 12),
                Size = new Size(165, 16),
                AutoEllipsis = true
            };

            valueLabel = new Label
            {
                Text = initialVal,
                Font = CafeTheme.FontHeading(12.2f),
                ForeColor = accent,
                Location = new Point(12, 32),
                Size = new Size(165, 28),
                AutoEllipsis = true
            };

            subLabel = new Label
            {
                Text = initialSub,
                Font = CafeTheme.FontSmall(7.9f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(12, 64),
                Size = new Size(165, 18),
                AutoEllipsis = true
            };

            card.Controls.Add(subLabel);
            card.Controls.Add(valueLabel);
            card.Controls.Add(lblTitle);
            return card;
        }

        private string GetSelectedShiftQueryValue()
        {
            return cboShiftFilter?.SelectedIndex switch
            {
                1 => "Ca Sáng",
                2 => "Ca Trưa",
                3 => "Ca Chiều",
                4 => "Ca Tối",
                _ => "TatCa"
            };
        }

        private async Task LoadReportAsync()
        {
            if (dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                NotificationService.Push("Khoảng thời gian không hợp lệ", "Ngày bắt đầu phải nhỏ hơn hoặc bằng ngày kết thúc.", NotificationKind.Warning, "reports");
                return;
            }

            string fromStr = dtpFrom.Value.ToString("yyyy-MM-dd");
            string toStr = dtpTo.Value.ToString("yyyy-MM-dd");
            string shiftParam = Uri.EscapeDataString(GetSelectedShiftQueryValue());

            var res = await ApiService.GetAsync<RevenueReportDto>($"api/reports/revenue?from={fromStr}&to={toStr}&shift={shiftParam}");
            if (IsDisposed || !IsHandleCreated) return;
            if (!res.Success || res.Data == null)
            {
                NotificationService.Push("Không thể tải báo cáo", res.Message, NotificationKind.Warning, "reports");
                return;
            }

            _report = res.Data;
            lblKpiRevenue.Text = $"{_report.TongDoanhThu:N0} đ";
            lblKpiOrders.Text = $"{_report.TongSoDon:N0} đơn";
            lblKpiOrdersSub.Text = $"TB: {_report.GiaTriTrungBinh:N0} đ / đơn";
            lblKpiCogs.Text = $"{_report.TongGiaVonNguyenLieu:N0} đ";
            lblKpiCogsSub.Text = $"{_report.TyLeGiaVonPhanTram:0.#}% doanh thu (Size L 1.3x)";
            lblKpiGrossProfit.Text = $"{_report.LoiNhuanGop:N0} đ";
            lblKpiPayroll.Text = $"{_report.TongLuongNhanVien:N0} đ";
            lblKpiNetProfit.Text = $"{_report.LoiNhuanRong:N0} đ";
            lblKpiNetProfit.ForeColor = _report.LoiNhuanRong >= 0 ? CafeTheme.CoffeePrimary : CafeTheme.DangerRed;
            lblKpiNetSub.Text = _report.ShiftFilter != "Tất cả"
                ? $"Lọc theo {_report.ShiftFilter} (DT−GV−Lương)"
                : "DT − Giá vốn NL − Lương";

            dgvInvoices.Rows.Clear();
            foreach (var inv in _report.PaidInvoices)
            {
                dgvInvoices.Rows.Add(
                    $"#{inv.MaHD}",
                    inv.NgayLap.ToString("dd/MM/yyyy HH:mm"),
                    inv.TenBan,
                    inv.KhachHang,
                    inv.ThuNgan,
                    inv.PhuongThucTT,
                    $"{inv.TienGiam:N0} đ",
                    $"{inv.ThucThu:N0} đ");
            }

            dgvPayroll.Rows.Clear();
            int totalShifts = 0;
            int totalMinutes = 0;
            decimal totalBaseSalary = 0;
            foreach (var p in _report.StaffPayrolls)
            {
                totalShifts += p.SoCaLam;
                totalMinutes += p.TongPhutLamThucTe;
                totalBaseSalary += p.TongLuongCa;
                dgvPayroll.Rows.Add(
                    p.MaNV,
                    p.HoTen,
                    p.ChucVu,
                    $"{p.LuongTheoGio:N0} đ/h",
                    p.SoCaLam,
                    ShiftSchedules.FormatDuration(p.TongPhutLamThucTe),
                    $"{p.SoCaDungGioHoacSom} ca",
                    p.SoCaDiTre,
                    $"{p.TongLuongCa:N0} đ",
                    $"{p.TongThuong:N0} đ",
                    $"{p.TongThucLanh:N0} đ");
            }
            lblPayrollSummary.Text =
                $"Kỳ {_report.FromDate:dd/MM/yyyy} - {_report.ToDate:dd/MM/yyyy} ({_report.ShiftFilter}): Tổng {totalShifts} ca ({ShiftSchedules.FormatDuration(totalMinutes)})  •  " +
                $"Lương giờ: {totalBaseSalary:N0} đ  •  Thưởng: {_report.TongThuongNhanVien:N0} đ  •  " +
                $"Tổng chi lương: {_report.TongLuongNhanVien:N0} đ  •  COGS: {_report.TongGiaVonNguyenLieu:N0} đ  •  Lợi nhuận ròng: {_report.LoiNhuanRong:N0} đ";

            pnlRevenueChart.Invalidate();
            pnlTopItemsChart.Invalidate();
        }

        private void BtnExportCsv_Click(object? sender, EventArgs e)
        {
            if (_report == null)
            {
                NotificationService.Push("Trống dữ liệu", "Chưa có dữ liệu báo cáo để xuất CSV.", NotificationKind.Warning, "reports");
                return;
            }

            if (_activeTab == 2)
            {
                ExportPayrollCsv();
                return;
            }

            if (_report.PaidInvoices.Count == 0)
            {
                NotificationService.Push("Trống dữ liệu", "Không có hóa đơn nào trong khoảng thời gian đã chọn để xuất CSV.", NotificationKind.Warning, "reports");
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Filter = "CSV File (*.csv)|*.csv",
                FileName = $"BaoCaoDoanhThu_{_report.FromDate:yyyyMMdd}_{_report.ToDate:yyyyMMdd}.csv"
            };
            if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;

            var sb = new StringBuilder();
            sb.AppendLine("MaHD,ThoiGian,Ban,KhachHang,ThuNgan,PhuongThuc,MaKM,TongTien,TienGiam,ThucThu");
            foreach (var inv in _report.PaidInvoices)
            {
                sb.AppendLine(string.Join(",",
                    inv.MaHD,
                    inv.NgayLap.ToString("yyyy-MM-dd HH:mm:ss"),
                    FormatCsvField(inv.TenBan),
                    FormatCsvField(inv.KhachHang),
                    FormatCsvField(inv.ThuNgan),
                    FormatCsvField(inv.PhuongThucTT),
                    FormatCsvField(inv.MaKM),
                    inv.TongTien.ToString("0"),
                    inv.TienGiam.ToString("0"),
                    inv.ThucThu.ToString("0")));
            }

            WriteCsvFile(sfd.FileName, sb.ToString());
        }

        private void ExportPayrollCsv()
        {
            if (_report == null || _report.StaffPayrolls.Count == 0)
            {
                NotificationService.Push("Trống dữ liệu", "Không có dữ liệu bảng lương để xuất CSV.", NotificationKind.Warning, "reports");
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Filter = "CSV File (*.csv)|*.csv",
                FileName = $"BangLuongNhanVien_{_report.FromDate:yyyyMMdd}_{_report.ToDate:yyyyMMdd}.csv"
            };
            if (sfd.ShowDialog(FindForm()) != DialogResult.OK) return;

            var sb = new StringBuilder();
            sb.AppendLine("MaNV,HoTen,ChucVu,LuongTheoGio,SoCaLam,TongGioLam,TongPhutLamThucTe,SoCaDungGioHoacSom,SoCaDiTre,TongLuongGio,TongThuong,TongThucLanh");
            foreach (var p in _report.StaffPayrolls)
            {
                sb.AppendLine(string.Join(",",
                    p.MaNV,
                    FormatCsvField(p.HoTen),
                    FormatCsvField(p.ChucVu),
                    p.LuongTheoGio.ToString("0"),
                    p.SoCaLam,
                    FormatCsvField(ShiftSchedules.FormatDuration(p.TongPhutLamThucTe)),
                    p.TongPhutLamThucTe,
                    p.SoCaDungGioHoacSom,
                    p.SoCaDiTre,
                    p.TongLuongCa.ToString("0"),
                    p.TongThuong.ToString("0"),
                    p.TongThucLanh.ToString("0")));
            }

            WriteCsvFile(sfd.FileName, sb.ToString());
        }

        private static void WriteCsvFile(string fileName, string content)
        {
            try
            {
                File.WriteAllText(fileName, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                NotificationService.Push("Xuất CSV thành công", $"Đã lưu file báo cáo tại: {fileName}", NotificationKind.Success, "reports");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                NotificationService.Push("Lỗi xuất CSV", $"Không thể ghi file: {ex.Message}", NotificationKind.Warning, "reports");
            }
        }

        public static string FormatCsvField(string? value)
        {
            string raw = value ?? string.Empty;
            if (raw.Length > 0 && (raw[0] == '=' || raw[0] == '+' || raw[0] == '-' || raw[0] == '@' || raw[0] == '\t' || raw[0] == '\r'))
                raw = "'" + raw;
            return "\"" + raw.Replace("\"", "\"\"") + "\"";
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
            decimal stepUnit = maxVal <= 100_000m ? 25_000m : maxVal <= 500_000m ? 100_000m : maxVal <= 2_000_000m ? 500_000m : 1_000_000m;
            decimal axisMax = Math.Ceiling(maxVal / stepUnit) * stepUnit;

            using var gridPen = new Pen(Color.FromArgb(236, 229, 222), 1f) { DashStyle = DashStyle.Dash };
            using var axisPen = new Pen(CafeTheme.BorderNormal, 1.5f);
            using var labelBrush = new SolidBrush(CafeTheme.TextSecondary);
            using var axisFont = CafeTheme.FontSmall(8f);
            using var valFont = new Font("Segoe UI Semibold", 7.8f, FontStyle.Bold);

            const int ticks = 4;
            for (int i = 0; i <= ticks; i++)
            {
                float y = plot.Bottom - (plot.Height * i / (float)ticks);
                g.DrawLine(i == 0 ? axisPen : gridPen, plot.Left, y, plot.Right, y);

                decimal val = axisMax * i / ticks;
                string txt = val >= 1_000_000m ? $"{val / 1_000_000m:0.##}M" : val >= 1_000m ? $"{val / 1_000m:0}k" : "0";
                var sz = g.MeasureString(txt, axisFont);
                g.DrawString(txt, axisFont, labelBrush, plot.Left - sz.Width - 6, y - sz.Height / 2f);
            }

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
                    if (barRect.Width <= 0 || barRect.Height <= 0)
                        continue;
                    using var barPath = CafeTheme.CreateRoundedPath(barRect, Math.Min(6, barRect.Height / 2));
                    using var grad = new LinearGradientBrush(barRect, CafeTheme.CaramelAccent, CafeTheme.CoffeePrimary, LinearGradientMode.Vertical);
                    g.FillPath(grad, barPath);

                    if (count <= 16 && pt.Revenue > 0)
                    {
                        string valText = pt.Revenue >= 1_000_000m ? $"{pt.Revenue / 1_000_000m:0.#}M" : $"{pt.Revenue / 1_000m:0}k";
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
                DrawEmptyState(g, pnlTopItemsChart.ClientRectangle, "Bật 'Lọc Top món' ở thanh bộ lọc để xem xếp hạng.");
                return;
            }

            var items = _report?.TopSellingItems ?? new List<TopSellingItemDto>();
            if (items.Count == 0)
            {
                DrawEmptyState(g, pnlTopItemsChart.ClientRectangle, "Chưa có dữ liệu món bán ra trong khoảng thời gian này.");
                return;
            }

            Color[] palette =
            {
                CafeTheme.CoffeePrimary,
                CafeTheme.CaramelAccent,
                CafeTheme.SuccessGreen,
                CafeTheme.InfoBlue,
                CafeTheme.WarningAmber,
                CafeTheme.EspressoMid
            };

            if (chkDonutMode.Checked)
            {
                DrawTopItemsDonut(g, items, palette);
                return;
            }

            int maxQty = Math.Max(1, items.Max(x => x.TongSoLuong));
            int padX = 8;
            int topY = 10;
            int rowCount = Math.Min(10, items.Count);
            int availH = Math.Max(180, pnlTopItemsChart.Height - topY - 10);
            int rowH = Math.Min(42, Math.Max(28, availH / rowCount));
            int barAreaStart = 155;
            int barMaxW = Math.Max(60, pnlTopItemsChart.Width - barAreaStart - 115);

            using var nameFont = CafeTheme.FontBodyBold(8.8f);
            using var statFont = CafeTheme.FontSmall(8.5f);
            using var nameBrush = new SolidBrush(CafeTheme.TextPrimary);
            using var statBrush = new SolidBrush(CafeTheme.TextSecondary);
            using var trackBrush = new SolidBrush(CafeTheme.CreamBg);
            using var nameSf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center };
            using var statSf = new StringFormat { LineAlignment = StringAlignment.Center };

            for (int i = 0; i < rowCount; i++)
            {
                var item = items[i];
                int y = topY + i * rowH;

                var nameRect = new RectangleF(padX, y + 4, barAreaStart - padX - 8, rowH - 8);
                g.DrawString($"#{i + 1} {item.TenMon}", nameFont, nameBrush, nameRect, nameSf);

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
                var statRect = new RectangleF(barAreaStart + barMaxW + 8, y + 4, 105, rowH - 8);
                g.DrawString(stat, statFont, statBrush, statRect, statSf);
            }
        }

        private void DrawTopItemsDonut(Graphics g, List<TopSellingItemDto> items, Color[] palette)
        {
            var top = items.Take(6).ToList();
            int totalQty = Math.Max(1, top.Sum(x => x.TongSoLuong));

            int size = Math.Min(pnlTopItemsChart.Height - 40, Math.Max(130, pnlTopItemsChart.Width / 2 - 20));
            int cx = 18;
            int cy = (pnlTopItemsChart.Height - size) / 2;
            var pieRect = new Rectangle(cx, cy, size, size);

            float startAngle = -90f;
            for (int i = 0; i < top.Count; i++)
            {
                float sweep = (float)(top[i].TongSoLuong * 360.0 / totalQty);
                using var br = new SolidBrush(palette[i % palette.Length]);
                g.FillPie(br, pieRect, startAngle, sweep);
                startAngle += sweep;
            }

            // Lỗ tròn giữa tạo hiệu ứng Donut sang trọng
            int inner = (int)(size * 0.52);
            var hole = new Rectangle(cx + (size - inner) / 2, cy + (size - inner) / 2, inner, inner);
            using var whiteBr = new SolidBrush(Color.White);
            g.FillEllipse(whiteBr, hole);

            using var centerFont = CafeTheme.FontHeading(11f);
            using var centerSub = CafeTheme.FontSmall(8f);
            using var darkBr = new SolidBrush(CafeTheme.EspressoDark);
            using var secBr = new SolidBrush(CafeTheme.TextSecondary);
            using var centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString($"{totalQty} ly", centerFont, darkBr, new RectangleF(hole.X, hole.Y - 8, hole.Width, hole.Height), centerSf);
            g.DrawString("Top bán chạy", centerSub, secBr, new RectangleF(hole.X, hole.Y + 14, hole.Width, hole.Height), centerSf);

            // Chú thích bên phải
            int lx = cx + size + 20;
            int ly = Math.Max(18, cy + 6);
            using var legFont = CafeTheme.FontBodyBold(8.6f);
            using var pctFont = CafeTheme.FontSmall(8.2f);
            using var trimSf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

            for (int i = 0; i < top.Count; i++)
            {
                var it = top[i];
                double pct = it.TongSoLuong * 100.0 / totalQty;
                using var swBr = new SolidBrush(palette[i % palette.Length]);
                g.FillRectangle(swBr, lx, ly + 4, 12, 12);

                int availW = Math.Max(60, pnlTopItemsChart.Width - lx - 22);
                g.DrawString(it.TenMon, legFont, darkBr, new RectangleF(lx + 18, ly, availW, 18), trimSf);
                g.DrawString($"{it.TongSoLuong} ly ({pct:0.0}%)", pctFont, secBr, new RectangleF(lx + 18, ly + 17, availW, 16), trimSf);
                ly += 40;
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
