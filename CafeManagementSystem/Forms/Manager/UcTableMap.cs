using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcTableMap : UserControl
    {
        private Panel pnlLeft = null!;
        private Panel pnlRight = null!;
        private FlowLayoutPanel flpTables = null!;

        // Thanh bộ lọc trạng thái trên đầu sơ đồ bàn
        private RoundedButton btnFilterAll = null!;
        private RoundedButton btnFilterTrong = null!;
        private RoundedButton btnFilterPhucVu = null!;
        private RoundedButton btnFilterThanhToan = null!;
        private RoundedButton btnRefresh = null!;
        private string _activeFilter = "All";

        // Panel chi tiết bàn bên phải
        private Label lblSelTableName = null!;
        private Label lblSelTableStatus = null!;
        private Label lblOrderSummary = null!;
        private FlowLayoutPanel flpOrderDetails = null!;
        private Label lblTotalValue = null!;

        private RoundedButton btnMoveTable = null!;
        private RoundedButton btnMergeTable = null!;
        private RoundedButton btnSplitTable = null!;
        private RoundedButton btnForceRelease = null!;
        private RoundedButton btnCheckout = null!;

        private List<TableDto> _tables = new();
        private readonly Dictionary<int, TableCardControl> _tableCards = new();
        private int _selectedMaBan = 0;
        private PosTableDetailDto? _currentDetail;
        private bool _isBusy = false;

        public UcTableMap()
        {
            DoubleBuffered = true;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            BuildUI();
            SubscribeSignalR();

            Load += async (s, e) => await LoadTablesAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();

            BuildRightDetailPanel();
            BuildLeftMapArea();

            Controls.Add(pnlLeft);
            Controls.Add(pnlRight);

            ResumeLayout(false);
        }

        private void BuildLeftMapArea()
        {
            pnlLeft = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 0, 14, 0)
            };

            // Thanh bộ lọc + thống kê nhanh
            var pnlFilterBar = new RoundedPanel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BorderRadius = 12,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Padding = new Padding(12, 11, 12, 11)
            };

            btnFilterAll = CreateFilterButton("Tất cả (0)", "All", new Point(14, 12), 116);
            btnFilterTrong = CreateFilterButton("● Trống (0)", TableStatus.Trong, new Point(138, 12), 124);
            btnFilterPhucVu = CreateFilterButton("● Phục vụ (0)", TableStatus.DangPhucVu, new Point(270, 12), 140);
            btnFilterThanhToan = CreateFilterButton("● Chờ TT (0)", TableStatus.ChoThanhToan, new Point(418, 12), 134);

            btnRefresh = new RoundedButton
            {
                Text = "↻ Làm mới",
                Size = new Size(106, 38),
                Dock = DockStyle.Right,
                BorderRadius = 9,
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.SoftInputBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                ForeColor = CafeTheme.TextPrimary,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnRefresh.Click += async (s, e) => await LoadTablesAsync();

            pnlFilterBar.Controls.AddRange(new Control[]
            {
                btnFilterAll, btnFilterTrong, btnFilterPhucVu, btnFilterThanhToan, btnRefresh
            });

            // Khoảng đệm nhỏ dưới thanh filter
            var spacer = new Panel
            {
                Dock = DockStyle.Top,
                Height = 12,
                BackColor = Color.Transparent
            };

            // Lưới sơ đồ bàn
            var pnlGridHost = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                BorderRadius = 14,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Padding = new Padding(14)
            };

            flpTables = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.Transparent,
                Padding = new Padding(4)
            };
            pnlGridHost.Controls.Add(flpTables);

            pnlLeft.Controls.Add(pnlGridHost);
            pnlLeft.Controls.Add(spacer);
            pnlLeft.Controls.Add(pnlFilterBar);

            UpdateFilterButtonsAppearance();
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
                RenderTableCards();
            };
            return btn;
        }

        private void UpdateFilterButtonsAppearance()
        {
            var buttons = new[] { btnFilterAll, btnFilterTrong, btnFilterPhucVu, btnFilterThanhToan };
            foreach (var btn in buttons)
            {
                string key = btn.Tag?.ToString() ?? "All";
                bool active = key == _activeFilter;

                if (active)
                {
                    btn.NormalColor = key switch
                    {
                        TableStatus.Trong => CafeTheme.SuccessGreen,
                        TableStatus.DangPhucVu => CafeTheme.DangerRed,
                        TableStatus.ChoThanhToan => CafeTheme.WarningAmber,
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

        private void BuildRightDetailPanel()
        {
            pnlRight = new RoundedPanel
            {
                Dock = DockStyle.Right,
                Width = 436,
                BorderRadius = 14,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Padding = new Padding(16)
            };

            // 1. Header bàn đang chọn
            var pnlDetailHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 84,
                BackColor = Color.Transparent
            };
            pnlDetailHeader.Paint += (s, e) =>
            {
                using var pen = new Pen(CafeTheme.BorderNormal, 1f);
                e.Graphics.DrawLine(pen, 0, pnlDetailHeader.Height - 1, pnlDetailHeader.Width, pnlDetailHeader.Height - 1);
            };

            lblSelTableName = new Label
            {
                Text = "Chọn một bàn",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = CafeTheme.TextPrimary,
                Location = new Point(0, 2),
                Size = new Size(250, 32),
                AutoEllipsis = true
            };

            lblSelTableStatus = new Label
            {
                Text = "CHƯA CHỌN",
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = CafeTheme.TextSecondary,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(268, 6),
                Size = new Size(134, 26)
            };

            lblOrderSummary = new Label
            {
                Text = "Bấm vào một thẻ bàn ở sơ đồ bên trái để xem chi tiết đơn hàng và thao tác.",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(0, 40),
                Size = new Size(402, 36)
            };

            pnlDetailHeader.Controls.AddRange(new Control[] { lblSelTableName, lblSelTableStatus, lblOrderSummary });

            // 2. Footer Tổng tiền + Các nút nghiệp vụ bàn & Thanh toán
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 208,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 10, 0, 0)
            };
            pnlFooter.Paint += (s, e) =>
            {
                using var pen = new Pen(CafeTheme.BorderNormal, 1f);
                e.Graphics.DrawLine(pen, 0, 0, pnlFooter.Width, 0);
            };

            var lblTotalCaption = new Label
            {
                Text = "Tạm tính bàn hiện tại:",
                Font = CafeTheme.FontBodyBold(10f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(0, 12),
                Size = new Size(180, 26)
            };

            lblTotalValue = new Label
            {
                Text = "0đ",
                Font = new Font("Segoe UI", 15.5f, FontStyle.Bold),
                ForeColor = CafeTheme.CoffeePrimary,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(185, 6),
                Size = new Size(217, 34)
            };

            btnMoveTable = new RoundedButton
            {
                Text = "⇄ Chuyển bàn",
                Location = new Point(0, 50),
                Size = new Size(196, 40),
                BorderRadius = 9,
                NormalColor = CafeTheme.InfoBlue,
                HoverColor = Color.FromArgb(24, 104, 178),
                ForeColor = Color.White,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnMoveTable.Click += async (s, e) => await HandleMoveTableAsync();

            btnMergeTable = new RoundedButton
            {
                Text = "⊞ Gộp bàn",
                Location = new Point(206, 50),
                Size = new Size(196, 40),
                BorderRadius = 9,
                NormalColor = CafeTheme.CoffeePrimary,
                HoverColor = CafeTheme.CoffeeHover,
                ForeColor = Color.White,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnMergeTable.Click += async (s, e) => await HandleMergeTableAsync();

            btnSplitTable = new RoundedButton
            {
                Text = "✂ Tách bàn",
                Location = new Point(0, 98),
                Size = new Size(196, 40),
                BorderRadius = 9,
                NormalColor = CafeTheme.WarningAmber,
                HoverColor = Color.FromArgb(196, 125, 10),
                ForeColor = Color.White,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnSplitTable.Click += async (s, e) => await HandleSplitTableAsync();

            btnForceRelease = new RoundedButton
            {
                Text = "✕ Giải phóng bàn",
                Location = new Point(206, 98),
                Size = new Size(196, 40),
                BorderRadius = 9,
                NormalColor = CafeTheme.DangerRed,
                HoverColor = Color.FromArgb(175, 42, 42),
                ForeColor = Color.White,
                Font = CafeTheme.FontBodyBold(9.2f)
            };
            btnForceRelease.Click += async (s, e) => await HandleForceReleaseAsync();

            btnCheckout = new RoundedButton
            {
                Text = "💳 THANH TOÁN TẠI QUẦY",
                Location = new Point(0, 148),
                Size = new Size(402, 46),
                BorderRadius = 10,
                NormalColor = CafeTheme.SuccessGreen,
                HoverColor = CafeTheme.SuccessHover,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold)
            };
            btnCheckout.Click += BtnCheckout_Click;

            pnlFooter.Controls.AddRange(new Control[]
            {
                lblTotalCaption, lblTotalValue,
                btnMoveTable, btnMergeTable, btnSplitTable, btnForceRelease, btnCheckout
            });

            // 3. Danh sách đơn hàng & món của bàn đang chọn
            flpOrderDetails = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 10, 0, 10)
            };

            pnlRight.Controls.Add(flpOrderDetails);
            pnlRight.Controls.Add(pnlFooter);
            pnlRight.Controls.Add(pnlDetailHeader);

            SetActionButtonsState(null);
        }

        // =====================================================================
        // TẢI DỮ LIỆU & RENDER SƠ ĐỒ BÀN + CHI TIẾT BÀN
        // =====================================================================

        public async Task LoadTablesAsync()
        {
            if (_isBusy) return;
            _isBusy = true;
            btnRefresh.Enabled = false;

            try
            {
                var res = await ApiService.GetAsync<List<TableDto>>("api/tables");
                if (!res.Success || res.Data == null)
                {
                    MessageBox.Show(res.Message, "Lỗi tải sơ đồ bàn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _tables = res.Data.OrderBy(t => t.MaBan).ToList();
                UpdateStatusCounts();
                RenderTableCards();

                // Giữ nguyên bàn đang chọn hoặc tự động chọn bàn đầu tiên
                if (_selectedMaBan > 0 && _tables.Any(t => t.MaBan == _selectedMaBan))
                {
                    await SelectTableAsync(_selectedMaBan);
                }
                else if (_tables.Count > 0)
                {
                    await SelectTableAsync(_tables[0].MaBan);
                }
            }
            finally
            {
                btnRefresh.Enabled = true;
                _isBusy = false;
            }
        }

        private void UpdateStatusCounts()
        {
            int total = _tables.Count;
            int trong = _tables.Count(t => t.TrangThai == TableStatus.Trong);
            int phucVu = _tables.Count(t => t.TrangThai == TableStatus.DangPhucVu);
            int thanhToan = _tables.Count(t => t.TrangThai == TableStatus.ChoThanhToan);

            btnFilterAll.Text = $"Tất cả ({total})";
            btnFilterTrong.Text = $"● Trống ({trong})";
            btnFilterPhucVu.Text = $"● Phục vụ ({phucVu})";
            btnFilterThanhToan.Text = $"● Chờ TT ({thanhToan})";
        }

        private void RenderTableCards()
        {
            flpTables.SuspendLayout();
            flpTables.Controls.Clear();
            _tableCards.Clear();

            var filtered = _activeFilter == "All"
                ? _tables
                : _tables.Where(t => t.TrangThai == _activeFilter).ToList();

            if (filtered.Count == 0)
            {
                flpTables.Controls.Add(new Label
                {
                    Text = "Không có bàn nào phù hợp với bộ lọc hiện tại.",
                    Font = CafeTheme.FontBody(10f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Margin = new Padding(12, 20, 12, 12)
                });
                flpTables.ResumeLayout();
                return;
            }

            foreach (var table in filtered)
            {
                var card = new TableCardControl(table)
                {
                    Size = new Size(168, 128),
                    Margin = new Padding(8),
                    IsSelected = table.MaBan == _selectedMaBan
                };
                int maBan = table.MaBan;
                card.Click += async (s, e) => await SelectTableAsync(maBan);

                _tableCards[table.MaBan] = card;
                flpTables.Controls.Add(card);
            }

            flpTables.ResumeLayout();
        }

        private async Task SelectTableAsync(int maBan)
        {
            _selectedMaBan = maBan;
            foreach (var kvp in _tableCards)
            {
                kvp.Value.IsSelected = kvp.Key == maBan;
            }

            var res = await ApiService.GetAsync<PosTableDetailDto>($"api/pos/tables/{maBan}/detail");
            if (IsDisposed) return;

            if (!res.Success || res.Data == null)
            {
                lblOrderSummary.Text = res.Message;
                return;
            }

            _currentDetail = res.Data;
            RenderTableDetail(res.Data);
        }

        private void RenderTableDetail(PosTableDetailDto detail)
        {
            lblSelTableName.Text = detail.Table.TenBan;
            lblSelTableStatus.Text = FormatTableStatus(detail.Table.TrangThai).ToUpperInvariant();
            lblSelTableStatus.BackColor = GetTableAccentColor(detail.Table.TrangThai);

            if (detail.ActiveOrders.Count == 0)
            {
                lblOrderSummary.Text = detail.Table.TrangThai == TableStatus.Trong
                    ? "Bàn đang trống, sẵn sàng đón khách mới."
                    : "Bàn chưa phát sinh đơn hàng nào đang hoạt động.";
            }
            else
            {
                lblOrderSummary.Text =
                    $"{detail.ActiveOrders.Count} đơn đang hoạt động  •  Chờ duyệt: {detail.SoDonChoXacNhan}  |  Đang pha: {detail.SoDonDangPhaChe}  |  Xong: {detail.SoDonDaHoanThanh}";
            }

            lblTotalValue.Text = $"{detail.TongTienTamTinh:N0}đ";

            flpOrderDetails.SuspendLayout();
            flpOrderDetails.Controls.Clear();

            if (detail.ActiveOrders.Count == 0)
            {
                flpOrderDetails.Controls.Add(new Label
                {
                    Text = "Chưa có món nào trên bàn này.",
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextSecondary,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Size = new Size(382, 120),
                    Margin = new Padding(0, 40, 0, 0)
                });
            }
            else
            {
                foreach (var order in detail.ActiveOrders)
                {
                    flpOrderDetails.Controls.Add(CreateOrderSummaryCard(order));
                }
            }

            flpOrderDetails.ResumeLayout();
            SetActionButtonsState(detail);
        }

        private Control CreateOrderSummaryCard(OrderDto order)
        {
            int cardWidth = 382;
            int itemBlockHeight = 0;

            var card = new RoundedPanel
            {
                Width = cardWidth,
                BorderRadius = 10,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Margin = new Padding(0, 0, 0, 10)
            };

            var lblHeader = new Label
            {
                Text = $"Đơn #{order.MaHD}  •  {order.NgayLap:HH:mm}",
                Font = CafeTheme.FontBodyBold(9.5f),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(12, 10),
                Size = new Size(210, 22)
            };

            var lblStatus = new Label
            {
                Text = FormatOrderStatus(order.TrangThaiDon),
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = GetOrderStatusColor(order.TrangThaiDon),
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(cardWidth - 132, 9),
                Size = new Size(120, 22)
            };

            var lblCustomer = new Label
            {
                Text = $"Khách: {(string.IsNullOrWhiteSpace(order.TenKH) ? "Khách vãng lai" : order.TenKH)}",
                Font = CafeTheme.FontSmall(8.4f),
                ForeColor = CafeTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(12, 32),
                Size = new Size(cardWidth - 24, 18)
            };

            card.Controls.AddRange(new Control[] { lblHeader, lblStatus, lblCustomer });

            int y = 56;
            foreach (var item in order.Items)
            {
                var lblItem = new Label
                {
                    Text = $"{item.SoLuong}x  {item.TenMon}",
                    Font = CafeTheme.FontBodyBold(9f),
                    ForeColor = CafeTheme.TextPrimary,
                    BackColor = Color.Transparent,
                    Location = new Point(12, y),
                    Size = new Size(245, 20),
                    AutoEllipsis = true
                };

                var lblPrice = new Label
                {
                    Text = $"{item.ThanhTien:N0}đ",
                    Font = CafeTheme.FontBodyBold(9f),
                    ForeColor = CafeTheme.CoffeePrimary,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleRight,
                    Location = new Point(260, y),
                    Size = new Size(110, 20)
                };

                card.Controls.AddRange(new Control[] { lblItem, lblPrice });
                y += 20;

                if (!string.IsNullOrWhiteSpace(item.GhiChu))
                {
                    var lblNote = new Label
                    {
                        Text = $"↳ {item.GhiChu}",
                        Font = CafeTheme.FontSmall(8f),
                        ForeColor = CafeTheme.TextSecondary,
                        BackColor = Color.Transparent,
                        Location = new Point(22, y),
                        Size = new Size(346, 18),
                        AutoEllipsis = true
                    };
                    card.Controls.Add(lblNote);
                    y += 19;
                }

                y += 4;
            }

            itemBlockHeight = y + 8;
            card.Height = Math.Max(82, itemBlockHeight);
            return card;
        }

        private void SetActionButtonsState(PosTableDetailDto? detail)
        {
            bool hasTable = detail != null;
            bool isOccupied = hasTable && detail!.Table.TrangThai != TableStatus.Trong;
            bool hasOrders = hasTable && detail!.ActiveOrders.Count > 0;

            btnMoveTable.Enabled = isOccupied || hasOrders;
            btnMergeTable.Enabled = isOccupied || hasOrders;
            btnSplitTable.Enabled = hasOrders;
            btnForceRelease.Enabled = isOccupied && !hasOrders;
            btnCheckout.Enabled = hasOrders;
        }

        // =====================================================================
        // NGHIỆP VỤ UC12: CHUYỂN BÀN / GỘP BÀN / TÁCH BÀN / GIẢI PHÓNG / THANH TOÁN
        // =====================================================================

        private async Task HandleMoveTableAsync()
        {
            if (_currentDetail == null) return;

            var emptyTables = _tables
                .Where(t => t.TrangThai == TableStatus.Trong && t.MaBan != _currentDetail.Table.MaBan)
                .ToList();

            if (emptyTables.Count == 0)
            {
                MessageBox.Show("Hiện không còn bàn Trống nào để chuyển sang.", "Không thể chuyển bàn",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new SelectTargetTableDialog(
                "Chuyển bàn",
                $"Chọn bàn Trống muốn chuyển toàn bộ đơn từ {_currentDetail.Table.TenBan} sang:",
                emptyTables);

            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedTable == null) return;

            var req = new MoveTableRequest
            {
                FromMaBan = _currentDetail.Table.MaBan,
                ToMaBan = dlg.SelectedTable.MaBan,
                MaNV = AppSession.CurrentUser?.UserId ?? 0
            };

            var res = await ApiService.PostAsync<MoveTableRequest, TableOperationResultDto>("api/pos/tables/move", req);
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Chuyển bàn thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Chuyển bàn thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _selectedMaBan = dlg.SelectedTable.MaBan;
            await LoadTablesAsync();
        }

        private async Task HandleMergeTableAsync()
        {
            if (_currentDetail == null) return;

            var occupiedTargets = _tables
                .Where(t => t.TrangThai != TableStatus.Trong && t.MaBan != _currentDetail.Table.MaBan)
                .ToList();

            if (occupiedTargets.Count == 0)
            {
                MessageBox.Show("Không có bàn nào khác đang phục vụ để gộp vào.", "Không thể gộp bàn",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new SelectTargetTableDialog(
                "Gộp bàn",
                $"Chọn bàn Chính đang phục vụ để gộp toàn bộ đơn của {_currentDetail.Table.TenBan} vào:",
                occupiedTargets);

            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedTable == null) return;

            var confirm = MessageBox.Show(
                $"Xác nhận gộp toàn bộ đơn từ {_currentDetail.Table.TenBan} vào {dlg.SelectedTable.TenBan}?\n{_currentDetail.Table.TenBan} sẽ được trả về trạng thái Trống.",
                "Xác nhận gộp bàn",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            var req = new MergeTableRequest
            {
                SourceMaBan = _currentDetail.Table.MaBan,
                TargetMaBan = dlg.SelectedTable.MaBan,
                MaNV = AppSession.CurrentUser?.UserId ?? 0
            };

            var res = await ApiService.PostAsync<MergeTableRequest, TableOperationResultDto>("api/pos/tables/merge", req);
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Gộp bàn thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Gộp bàn thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _selectedMaBan = dlg.SelectedTable.MaBan;
            await LoadTablesAsync();
        }

        private async Task HandleSplitTableAsync()
        {
            if (_currentDetail == null || _currentDetail.ActiveOrders.Count == 0) return;

            var emptyTables = _tables
                .Where(t => t.TrangThai == TableStatus.Trong && t.MaBan != _currentDetail.Table.MaBan)
                .ToList();

            if (emptyTables.Count == 0)
            {
                MessageBox.Show("Hiện không còn bàn Trống nào để tách món sang.", "Không thể tách bàn",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new SplitTableDialog(_currentDetail, emptyTables);
            if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedTargetTable == null || dlg.SelectedItems.Count == 0)
                return;

            var req = new SplitTableRequest
            {
                SourceMaBan = _currentDetail.Table.MaBan,
                TargetMaBan = dlg.SelectedTargetTable.MaBan,
                MaNV = AppSession.CurrentUser?.UserId ?? 0,
                Items = dlg.SelectedItems
            };

            var res = await ApiService.PostAsync<SplitTableRequest, TableOperationResultDto>("api/pos/tables/split", req);
            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Tách bàn thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Tách bàn thành công", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _selectedMaBan = dlg.SelectedTargetTable.MaBan;
            await LoadTablesAsync();
        }

        private async Task HandleForceReleaseAsync()
        {
            if (_currentDetail == null) return;

            var confirm = MessageBox.Show(
                $"Xác nhận giải phóng {_currentDetail.Table.TenBan} về trạng thái Trống?",
                "Xác nhận giải phóng bàn",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            var req = new ForceReleaseTableRequest
            {
                MaNV = AppSession.CurrentUser?.UserId ?? 0,
                LyDo = "Thu ngân giải phóng thủ công trên sơ đồ bàn"
            };

            var res = await ApiService.PostAsync<ForceReleaseTableRequest, TableOperationResultDto>(
                $"api/pos/tables/force-release/{_currentDetail.Table.MaBan}", req);

            if (!res.Success)
            {
                MessageBox.Show(res.Message, "Giải phóng bàn thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(res.Message, "Đã giải phóng bàn", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await LoadTablesAsync();
        }

        private void BtnCheckout_Click(object? sender, EventArgs e)
        {
            if (_currentDetail == null) return;

            // =================================================================
            // ĐIỂM GẮN MODULE THANH TOÁN (BƯỚC 6 — TRẦN LÊ HOÀNG GIA):
            // Khi ghép FrmPaymentDialog.cs vào dự án, thay đoạn MessageBox dưới đây bằng:
            //   using var payDlg = new FrmPaymentDialog(_currentDetail.Table.MaBan);
            //   if (payDlg.ShowDialog(this) == DialogResult.OK) _ = LoadTablesAsync();
            // =================================================================
            MessageBox.Show(
                $"Sẵn sàng thanh toán cho {_currentDetail.Table.TenBan}\n" +
                $"Số đơn đang hoạt động: {_currentDetail.ActiveOrders.Count}\n" +
                $"Tổng tiền tạm tính: {_currentDetail.TongTienTamTinh:N0}đ\n\n" +
                "(Chờ gắn FrmPaymentDialog của thành viên Trần Lê Hoàng Gia ở Bước 6 — Hỗ trợ Voucher, điểm CRM, Tiền mặt / VNPAY QR và in hóa đơn 80mm).",
                "Thanh toán tại quầy (Bước 6)",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        // =====================================================================
        // ĐỒNG BỘ SIGNALR REAL-TIME (AN TOÀN ĐA LUỒNG)
        // =====================================================================

        private void SubscribeSignalR()
        {
            SignalRService.OnTableStatusChanged += HandleTableStatusChanged;
            SignalRService.OnNewOrderReceived += HandleNewOrderReceived;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SignalRService.OnTableStatusChanged -= HandleTableStatusChanged;
                SignalRService.OnNewOrderReceived -= HandleNewOrderReceived;
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
                SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
            }
            base.Dispose(disposing);
        }

        private void HandleTableStatusChanged(TableStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;

                var existing = _tables.FirstOrDefault(t => t.MaBan == evt.MaBan);
                if (existing != null)
                {
                    existing.TrangThai = evt.TrangThai;
                    if (!string.IsNullOrWhiteSpace(evt.TenBan)) existing.TenBan = evt.TenBan;
                }
                else
                {
                    _tables.Add(new TableDto
                    {
                        MaBan = evt.MaBan,
                        TenBan = evt.TenBan,
                        TrangThai = evt.TrangThai
                    });
                    _tables = _tables.OrderBy(t => t.MaBan).ToList();
                }

                UpdateStatusCounts();
                RenderTableCards();

                if (_selectedMaBan == evt.MaBan)
                {
                    await SelectTableAsync(evt.MaBan);
                }
            });
        }

        private void HandleNewOrderReceived(OrderDto order)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                if (_selectedMaBan == order.MaBan)
                {
                    await SelectTableAsync(order.MaBan);
                }
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                if (_selectedMaBan == evt.MaBan)
                {
                    await SelectTableAsync(evt.MaBan);
                }
            });
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                await LoadTablesAsync();
            });
        }

        // =====================================================================
        // HELPER ĐỊNH DẠNG MÀU & TRẠNG THÁI
        // =====================================================================

        private static string FormatTableStatus(string status) => status switch
        {
            TableStatus.Trong => "Trống",
            TableStatus.DangPhucVu => "Đang phục vụ",
            TableStatus.ChoThanhToan => "Chờ thanh toán",
            TableStatus.DatTruoc => "Đặt trước",
            _ => status
        };

        private static Color GetTableAccentColor(string status) => status switch
        {
            TableStatus.Trong => CafeTheme.SuccessGreen,
            TableStatus.DangPhucVu => CafeTheme.DangerRed,
            TableStatus.ChoThanhToan => CafeTheme.WarningAmber,
            TableStatus.DatTruoc => CafeTheme.InfoBlue,
            _ => CafeTheme.TextSecondary
        };

        private static Color GetTableSoftBgColor(string status) => status switch
        {
            TableStatus.Trong => Color.FromArgb(236, 249, 241),
            TableStatus.DangPhucVu => Color.FromArgb(253, 239, 239),
            TableStatus.ChoThanhToan => Color.FromArgb(254, 247, 230),
            TableStatus.DatTruoc => Color.FromArgb(236, 244, 253),
            _ => CafeTheme.CreamBg
        };

        private static string FormatOrderStatus(string status) => status switch
        {
            OrderStatus.ChoXacNhan => "Chờ xác nhận",
            OrderStatus.DangPhaChe => "Đang pha chế",
            OrderStatus.DaHoanThanh => "Đã hoàn thành",
            OrderStatus.DaThanhToan => "Đã thanh toán",
            OrderStatus.DaHuy => "Đã hủy",
            _ => status
        };

        private static Color GetOrderStatusColor(string status) => status switch
        {
            OrderStatus.ChoXacNhan => CafeTheme.WarningAmber,
            OrderStatus.DangPhaChe => CafeTheme.InfoBlue,
            OrderStatus.DaHoanThanh => CafeTheme.SuccessGreen,
            OrderStatus.DaHuy => CafeTheme.DangerRed,
            _ => CafeTheme.TextSecondary
        };

        // =====================================================================
        // NESTED UI CONTROLS & POPUP DIALOGS
        // =====================================================================

        private sealed class TableCardControl : Control
        {
            public TableDto TableData { get; }
            private bool _isSelected;
            private bool _isHovered;

            public bool IsSelected
            {
                get => _isSelected;
                set { _isSelected = value; Invalidate(); }
            }

            public TableCardControl(TableDto table)
            {
                TableData = table;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                _isHovered = true;
                Invalidate();
                base.OnMouseEnter(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                _isHovered = false;
                Invalidate();
                base.OnMouseLeave(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                Color accent = GetTableAccentColor(TableData.TrangThai);
                Color softBg = GetTableSoftBgColor(TableData.TrangThai);

                var rect = new Rectangle(1, 1, Width - 3, Height - 3);
                using var path = CafeTheme.CreateRoundedPath(rect, 14);
                using var fill = new SolidBrush(_isHovered ? Color.White : softBg);
                g.FillPath(fill, path);

                Color borderColor = _isSelected ? CafeTheme.EspressoDark : accent;
                float borderWidth = _isSelected ? 2.6f : 1.4f;
                using var pen = new Pen(borderColor, borderWidth);
                g.DrawPath(pen, path);

                // Dải màu nhận diện trạng thái ở cạnh trên thẻ bàn
                using var topBar = new SolidBrush(accent);
                g.FillRectangle(topBar, 14, 2, Width - 28, 5);

                // Mã số bàn tròn
                var dotRect = new Rectangle(14, 18, 34, 34);
                using var dotBrush = new SolidBrush(accent);
                g.FillEllipse(dotBrush, dotRect);
                using var numFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);
                TextRenderer.DrawText(g, TableData.MaBan.ToString("00"), numFont, dotRect, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // Tên bàn
                var titleRect = new Rectangle(56, 20, Width - 66, 30);
                using var titleFont = new Font("Segoe UI", 11.5f, FontStyle.Bold);
                TextRenderer.DrawText(g, TableData.TenBan, titleFont, titleRect, CafeTheme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                // Badge trạng thái dưới thẻ
                var pillRect = new Rectangle(14, Height - 42, Width - 28, 28);
                using var pillPath = CafeTheme.CreateRoundedPath(pillRect, 8);
                using var pillBrush = new SolidBrush(accent);
                g.FillPath(pillBrush, pillPath);

                using var pillFont = new Font("Segoe UI", 8.8f, FontStyle.Bold);
                TextRenderer.DrawText(g, FormatTableStatus(TableData.TrangThai), pillFont, pillRect, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private sealed class SelectTargetTableDialog : Form
        {
            private readonly ComboBox _cboTables;
            public TableDto? SelectedTable => _cboTables.SelectedItem as TableDto;

            public SelectTargetTableDialog(string title, string prompt, List<TableDto> candidateTables)
            {
                Text = title;
                ClientSize = new Size(420, 210);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = CafeTheme.SurfaceWhite;
                Font = CafeTheme.FontBody(10f);

                var lblPrompt = new Label
                {
                    Text = prompt,
                    Font = CafeTheme.FontBody(9.5f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(22, 20),
                    Size = new Size(376, 44)
                };

                _cboTables = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Location = new Point(22, 74),
                    Size = new Size(376, 32),
                    Font = CafeTheme.FontBodyBold(10f),
                    DataSource = candidateTables,
                    DisplayMember = nameof(TableDto.TenBan),
                    ValueMember = nameof(TableDto.MaBan)
                };

                var btnCancel = new RoundedButton
                {
                    Text = "Hủy bỏ",
                    Location = new Point(196, 142),
                    Size = new Size(96, 40),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.CreamBg,
                    HoverColor = CafeTheme.SoftInputBg,
                    BorderColor = CafeTheme.BorderNormal,
                    BorderThickness = 1f,
                    ForeColor = CafeTheme.TextPrimary,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

                var btnOk = new RoundedButton
                {
                    Text = "Xác nhận",
                    Location = new Point(302, 142),
                    Size = new Size(96, 40),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.CoffeePrimary,
                    HoverColor = CafeTheme.CoffeeHover,
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnOk.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };

                Controls.AddRange(new Control[] { lblPrompt, _cboTables, btnCancel, btnOk });
                AcceptButton = btnOk;
                CancelButton = btnCancel;
            }
        }

        private sealed class SplitTableDialog : Form
        {
            private readonly ComboBox _cboTarget;
            private readonly List<(OrderItemDto Item, NumericUpDown Nud)> _rows = new();

            public TableDto? SelectedTargetTable => _cboTarget.SelectedItem as TableDto;
            public List<SplitTableItemDto> SelectedItems { get; } = new();

            public SplitTableDialog(PosTableDetailDto sourceDetail, List<TableDto> emptyTables)
            {
                Text = $"Tách bàn — {sourceDetail.Table.TenBan}";
                ClientSize = new Size(560, 490);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = CafeTheme.SurfaceWhite;
                Font = CafeTheme.FontBody(9.5f);

                var lblTarget = new Label
                {
                    Text = "Chọn bàn Trống nhận món tách:",
                    Font = CafeTheme.FontBodyBold(9.5f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(20, 18),
                    Size = new Size(240, 24)
                };

                _cboTarget = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    Location = new Point(260, 14),
                    Size = new Size(278, 30),
                    Font = CafeTheme.FontBodyBold(9.8f),
                    DataSource = emptyTables,
                    DisplayMember = nameof(TableDto.TenBan),
                    ValueMember = nameof(TableDto.MaBan)
                };

                var lblHint = new Label
                {
                    Text = "Chọn số lượng từng món muốn tách sang bàn mới (để 0 nếu giữ lại bàn cũ):",
                    Font = CafeTheme.FontSmall(8.8f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(20, 52),
                    Size = new Size(520, 22)
                };

                var flpItems = new FlowLayoutPanel
                {
                    Location = new Point(20, 80),
                    Size = new Size(520, 332),
                    FlowDirection = FlowDirection.TopDown,
                    WrapContents = false,
                    AutoScroll = true,
                    BackColor = CafeTheme.CreamBg,
                    Padding = new Padding(8)
                };

                foreach (var order in sourceDetail.ActiveOrders)
                {
                    foreach (var item in order.Items)
                    {
                        var row = new RoundedPanel
                        {
                            Size = new Size(482, 56),
                            BorderRadius = 8,
                            FillColor = CafeTheme.SurfaceWhite,
                            BorderColor = CafeTheme.BorderNormal,
                            BorderThickness = 1f,
                            Margin = new Padding(0, 0, 0, 8)
                        };

                        var lblName = new Label
                        {
                            Text = $"[Đơn #{order.MaHD}]  {item.TenMon}",
                            Font = CafeTheme.FontBodyBold(9.2f),
                            ForeColor = CafeTheme.TextPrimary,
                            Location = new Point(12, 8),
                            Size = new Size(320, 20),
                            AutoEllipsis = true
                        };

                        var lblSub = new Label
                        {
                            Text = $"Hiện có: {item.SoLuong} phần  •  Đơn giá: {(item.DonGia + item.GiaTopping):N0}đ",
                            Font = CafeTheme.FontSmall(8.2f),
                            ForeColor = CafeTheme.TextSecondary,
                            Location = new Point(12, 30),
                            Size = new Size(320, 18)
                        };

                        var nud = new NumericUpDown
                        {
                            Location = new Point(392, 15),
                            Size = new Size(74, 26),
                            Minimum = 0,
                            Maximum = item.SoLuong,
                            Value = 0,
                            Font = CafeTheme.FontBodyBold(10f),
                            TextAlign = HorizontalAlignment.Center
                        };

                        var lblQtyCap = new Label
                        {
                            Text = "Tách:",
                            Font = CafeTheme.FontSmall(8.5f),
                            ForeColor = CafeTheme.TextSecondary,
                            Location = new Point(348, 18),
                            Size = new Size(42, 20)
                        };

                        row.Controls.AddRange(new Control[] { lblName, lblSub, lblQtyCap, nud });
                        flpItems.Controls.Add(row);
                        _rows.Add((item, nud));
                    }
                }

                var btnCancel = new RoundedButton
                {
                    Text = "Hủy bỏ",
                    Location = new Point(322, 428),
                    Size = new Size(100, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.CreamBg,
                    HoverColor = CafeTheme.SoftInputBg,
                    BorderColor = CafeTheme.BorderNormal,
                    BorderThickness = 1f,
                    ForeColor = CafeTheme.TextPrimary,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

                var btnConfirm = new RoundedButton
                {
                    Text = "Xác nhận tách",
                    Location = new Point(430, 428),
                    Size = new Size(110, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.WarningAmber,
                    HoverColor = Color.FromArgb(196, 125, 10),
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnConfirm.Click += (s, e) =>
                {
                    SelectedItems.Clear();
                    foreach (var (item, nud) in _rows)
                    {
                        int qty = (int)nud.Value;
                        if (qty > 0)
                        {
                            SelectedItems.Add(new SplitTableItemDto
                            {
                                MaCTHD = item.MaCTHD,
                                SoLuongTach = qty
                            });
                        }
                    }

                    if (SelectedItems.Count == 0)
                    {
                        MessageBox.Show("Vui lòng chọn số lượng tách (> 0) cho ít nhất 1 món.", "Chưa chọn món",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    DialogResult = DialogResult.OK;
                    Close();
                };

                Controls.AddRange(new Control[] { lblTarget, _cboTarget, lblHint, flpItems, btnCancel, btnConfirm });
                AcceptButton = btnConfirm;
                CancelButton = btnCancel;
            }
        }
    }
}