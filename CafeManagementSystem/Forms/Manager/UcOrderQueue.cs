using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Forms;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcOrderQueue : UserControl
    {
        private RoundedButton btnFilterAll = null!;
        private RoundedButton btnFilterPending = null!;
        private RoundedButton btnFilterPreparing = null!;
        private RoundedButton btnFilterDone = null!;
        private RoundedButton btnRefresh = null!;
        private TextBox txtSearch = null!;
        private FlowLayoutPanel flpOrders = null!;
        private Label lblSummaryBar = null!;

        private string _activeFilter = "All";
        private List<OrderDto> _orders = new();
        private bool _isLoading = false;

        public UcOrderQueue()
        {
            DoubleBuffered = true;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            BuildUI();
            SubscribeSignalR();

            Load += async (s, e) => await LoadOrdersAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();

            // 1. Thanh bộ lọc trạng thái & tìm kiếm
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

            btnFilterAll = CreateFilterButton("Tất cả (0)", "All", new Point(14, 13), 108);
            btnFilterPending = CreateFilterButton("● Chờ duyệt (0)", OrderStatus.ChoXacNhan, new Point(128, 13), 138);
            btnFilterPreparing = CreateFilterButton("● Đang pha (0)", OrderStatus.DangPhaChe, new Point(272, 13), 134);
            btnFilterDone = CreateFilterButton("● Hoàn thành (0)", OrderStatus.DaHoanThanh, new Point(412, 13), 144);

            var pnlRightTools = new Panel
            {
                Dock = DockStyle.Right,
                Width = 342,
                BackColor = Color.Transparent
            };

            var pnlSearchBox = new RoundedPanel
            {
                Location = new Point(0, 2),
                Size = new Size(224, 38),
                BorderRadius = 9,
                FillColor = CafeTheme.CreamBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f
            };

            txtSearch = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = CafeTheme.CreamBg,
                ForeColor = CafeTheme.TextPrimary,
                Font = CafeTheme.FontBody(9.5f),
                PlaceholderText = "Tìm mã đơn, tên bàn, khách...",
                Location = new Point(12, 9),
                Width = 200
            };
            txtSearch.TextChanged += (s, e) => RenderOrderCards();
            pnlSearchBox.Controls.Add(txtSearch);

            btnRefresh = new RoundedButton
            {
                Text = "↻ Làm mới",
                Location = new Point(234, 2),
                Size = new Size(106, 38),
                BorderRadius = 9,
                NormalColor = CafeTheme.CreamBg,
                HoverColor = CafeTheme.SoftInputBg,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                ForeColor = CafeTheme.TextPrimary,
                Font = CafeTheme.FontBodyBold(9f)
            };
            btnRefresh.Click += async (s, e) => await LoadOrdersAsync();

            pnlRightTools.Controls.AddRange(new Control[] { pnlSearchBox, btnRefresh });

            pnlTopBar.Controls.AddRange(new Control[]
            {
                btnFilterAll, btnFilterPending, btnFilterPreparing, btnFilterDone, pnlRightTools
            });

            // 2. Dải thông tin tóm tắt
            var pnlInfoStrip = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = Color.Transparent
            };

            lblSummaryBar = new Label
            {
                Text = "Đang tải danh sách đơn hàng hoạt động...",
                Font = CafeTheme.FontSmall(9f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(4, 10),
                AutoSize = true
            };
            pnlInfoStrip.Controls.Add(lblSummaryBar);

            // 3. Danh sách thẻ đơn hàng
            var pnlListHost = new RoundedPanel
            {
                Dock = DockStyle.Fill,
                BorderRadius = 14,
                FillColor = CafeTheme.SurfaceWhite,
                BorderColor = CafeTheme.BorderNormal,
                BorderThickness = 1f,
                Padding = new Padding(14)
            };

            flpOrders = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.Transparent,
                Padding = new Padding(4)
            };
            pnlListHost.Controls.Add(flpOrders);

            Controls.Add(pnlListHost);
            Controls.Add(pnlInfoStrip);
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
                RenderOrderCards();
            };
            return btn;
        }

        private void UpdateFilterButtonsAppearance()
        {
            var buttons = new[] { btnFilterAll, btnFilterPending, btnFilterPreparing, btnFilterDone };
            foreach (var btn in buttons)
            {
                string key = btn.Tag?.ToString() ?? "All";
                bool active = key == _activeFilter;

                if (active)
                {
                    btn.NormalColor = key switch
                    {
                        OrderStatus.ChoXacNhan => CafeTheme.WarningAmber,
                        OrderStatus.DangPhaChe => CafeTheme.InfoBlue,
                        OrderStatus.DaHoanThanh => CafeTheme.SuccessGreen,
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

        // =====================================================================
        // TẢI DỮ LIỆU & HIỂN THỊ DANH SÁCH THẺ ĐƠN HÀNG
        // =====================================================================

        public async Task LoadOrdersAsync()
        {
            if (_isLoading) return;
            _isLoading = true;
            btnRefresh.Enabled = false;

            try
            {
                var res = await ApiService.GetAsync<List<OrderDto>>("api/pos/orders");
                if (IsDisposed) return;

                if (!res.Success || res.Data == null)
                {
                    lblSummaryBar.Text = $"Lỗi tải đơn hàng: {res.Message}";
                    return;
                }

                _orders = res.Data;
                UpdateCounts();
                RenderOrderCards();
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
            int all = _orders.Count;
            int pending = _orders.Count(o => o.TrangThaiDon == OrderStatus.ChoXacNhan);
            int preparing = _orders.Count(o => o.TrangThaiDon == OrderStatus.DangPhaChe);
            int done = _orders.Count(o => o.TrangThaiDon == OrderStatus.DaHoanThanh);

            btnFilterAll.Text = $"Tất cả ({all})";
            btnFilterPending.Text = $"● Chờ duyệt ({pending})";
            btnFilterPreparing.Text = $"● Đang pha ({preparing})";
            btnFilterDone.Text = $"● Hoàn thành ({done})";

            lblSummaryBar.Text =
                $"Tổng cộng {all} đơn chưa thanh toán  •  {pending} đơn cần duyệt trừ kho ngay  •  {preparing} đơn đang ở KDS  •  {done} đơn đã pha xong";
        }

        private void RenderOrderCards()
        {
            flpOrders.SuspendLayout();
            flpOrders.Controls.Clear();

            string keyword = txtSearch.Text.Trim();
            IEnumerable<OrderDto> query = _orders;

            if (_activeFilter != "All")
            {
                query = query.Where(o => o.TrangThaiDon == _activeFilter);
            }

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                query = query.Where(o =>
                    o.MaHD.ToString().Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    (o.TenBan?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (o.TenKH?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    o.Items.Any(i => i.TenMon.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
            }

            var list = query.ToList();
            if (list.Count == 0)
            {
                flpOrders.Controls.Add(new Label
                {
                    Text = "Không có đơn hàng nào trong danh sách hiện tại.",
                    Font = CafeTheme.FontBody(10f),
                    ForeColor = CafeTheme.TextSecondary,
                    AutoSize = true,
                    Margin = new Padding(12, 24, 12, 12)
                });
                flpOrders.ResumeLayout();
                return;
            }

            foreach (var order in list)
            {
                flpOrders.Controls.Add(CreateOrderCard(order));
            }

            flpOrders.ResumeLayout();
        }

        private Control CreateOrderCard(OrderDto order)
        {
            int cardWidth = 342;
            Color accent = GetOrderAccent(order.TrangThaiDon);
            bool isPending = order.TrangThaiDon == OrderStatus.ChoXacNhan;
            bool isPreparing = order.TrangThaiDon == OrderStatus.DangPhaChe;

            var card = new RoundedPanel
            {
                Size = new Size(cardWidth, 326),
                BorderRadius = 13,
                FillColor = isPending ? Color.FromArgb(255, 251, 244) : CafeTheme.CreamBg,
                BorderColor = isPending ? CafeTheme.WarningAmber : CafeTheme.BorderNormal,
                BorderThickness = isPending ? 1.8f : 1.1f,
                Margin = new Padding(8)
            };

            // Thanh màu trạng thái ở đầu thẻ
            var topAccent = new Panel
            {
                Location = new Point(12, 2),
                Size = new Size(cardWidth - 24, 4),
                BackColor = accent
            };

            // Header thẻ
            string tenBan = string.IsNullOrWhiteSpace(order.TenBan) ? $"Bàn {order.MaBan}" : order.TenBan;
            var lblOrderTitle = new Label
            {
                Text = $"Đơn #{order.MaHD}  •  {tenBan}",
                Font = new Font("Segoe UI", 11.2f, FontStyle.Bold),
                ForeColor = CafeTheme.TextPrimary,
                BackColor = Color.Transparent,
                Location = new Point(14, 14),
                Size = new Size(200, 24),
                AutoEllipsis = true
            };

            var lblBadge = new Label
            {
                Text = FormatOrderStatus(order.TrangThaiDon).ToUpperInvariant(),
                Font = new Font("Segoe UI", 7.6f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = accent,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(cardWidth - 122, 14),
                Size = new Size(108, 22)
            };

            var elapsed = DateTime.Now - order.NgayLap;
            string elapsedText = elapsed.TotalMinutes < 1
                ? "Vừa đặt"
                : $"{(int)elapsed.TotalMinutes} phút trước";

            var lblMeta = new Label
            {
                Text = $"{order.NgayLap:HH:mm:ss} ({elapsedText})  •  {(string.IsNullOrWhiteSpace(order.TenKH) ? "Khách vãng lai" : order.TenKH)}",
                Font = CafeTheme.FontSmall(8.3f),
                ForeColor = CafeTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(14, 40),
                Size = new Size(cardWidth - 28, 18),
                AutoEllipsis = true
            };

            var divider1 = new Panel
            {
                Location = new Point(14, 64),
                Size = new Size(cardWidth - 28, 1),
                BackColor = CafeTheme.BorderNormal
            };

            // Vùng danh sách món có cuộn độc lập
            var flpItems = new FlowLayoutPanel
            {
                Location = new Point(10, 70),
                Size = new Size(cardWidth - 20, 152),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.Transparent
            };

            foreach (var item in order.Items)
            {
                var itemPanel = new Panel
                {
                    Width = cardWidth - 42,
                    Height = string.IsNullOrWhiteSpace(item.GhiChu) ? 26 : 44,
                    BackColor = Color.Transparent,
                    Margin = new Padding(2, 2, 2, 4)
                };

                var lblName = new Label
                {
                    Text = $"{item.SoLuong}x  {item.TenMon}",
                    Font = CafeTheme.FontBodyBold(9.2f),
                    ForeColor = CafeTheme.TextPrimary,
                    BackColor = Color.Transparent,
                    Location = new Point(2, 2),
                    Size = new Size(202, 20),
                    AutoEllipsis = true
                };

                var lblPrice = new Label
                {
                    Text = $"{item.ThanhTien:N0}đ",
                    Font = CafeTheme.FontBodyBold(9f),
                    ForeColor = CafeTheme.CoffeePrimary,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleRight,
                    Location = new Point(206, 2),
                    Size = new Size(90, 20)
                };

                itemPanel.Controls.AddRange(new Control[] { lblName, lblPrice });

                if (!string.IsNullOrWhiteSpace(item.GhiChu))
                {
                    var lblNote = new Label
                    {
                        Text = $"↳ {item.GhiChu}",
                        Font = CafeTheme.FontSmall(8f),
                        ForeColor = CafeTheme.TextSecondary,
                        BackColor = Color.Transparent,
                        Location = new Point(10, 22),
                        Size = new Size(286, 18),
                        AutoEllipsis = true
                    };
                    itemPanel.Controls.Add(lblNote);
                }

                flpItems.Controls.Add(itemPanel);
            }

            var divider2 = new Panel
            {
                Location = new Point(14, 228),
                Size = new Size(cardWidth - 28, 1),
                BackColor = CafeTheme.BorderNormal
            };

            var lblTotalCap = new Label
            {
                Text = $"Tổng cộng ({order.Items.Sum(i => i.SoLuong)} ly/món):",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                BackColor = Color.Transparent,
                Location = new Point(14, 236),
                Size = new Size(170, 22)
            };

            decimal payable = Math.Max(0m, order.TongTien - order.TienGiam);
            var lblTotal = new Label
            {
                Text = $"{payable:N0}đ",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = CafeTheme.CoffeePrimary,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(188, 232),
                Size = new Size(140, 26)
            };

            card.Controls.AddRange(new Control[]
            {
                topAccent, lblOrderTitle, lblBadge, lblMeta,
                divider1, flpItems, divider2, lblTotalCap, lblTotal
            });

            // Hàng nút hành động theo trạng thái đơn
            if (isPending)
            {
                var btnApprove = new RoundedButton
                {
                    Text = "✓ Duyệt & Chuyển KDS",
                    Location = new Point(14, 268),
                    Size = new Size(192, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.2f)
                };
                btnApprove.Click += async (s, e) => await ApproveOrderAsync(order, btnApprove);

                var btnReject = new RoundedButton
                {
                    Text = "✕ Từ chối",
                    Location = new Point(214, 268),
                    Size = new Size(114, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 42, 42),
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.2f)
                };
                btnReject.Click += async (s, e) => await CancelOrderAsync(order, isApprovedOrder: false, btnReject);

                card.Controls.AddRange(new Control[] { btnApprove, btnReject });
            }
            else if (isPreparing)
            {
                var btnCancelRollback = new RoundedButton
                {
                    Text = "↺ Hủy đơn & Hoàn trả kho",
                    Location = new Point(14, 268),
                    Size = new Size(cardWidth - 28, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 42, 42),
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.3f)
                };
                btnCancelRollback.Click += async (s, e) => await CancelOrderAsync(order, isApprovedOrder: true, btnCancelRollback);

                card.Controls.Add(btnCancelRollback);
            }
            else
            {
                var lblReady = new Label
                {
                    Text = "✓ Đã pha chế hoàn tất — Chờ thanh toán tại Sơ đồ bàn",
                    Font = CafeTheme.FontBodyBold(8.8f),
                    ForeColor = CafeTheme.SuccessGreen,
                    BackColor = Color.FromArgb(236, 249, 241),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Location = new Point(14, 270),
                    Size = new Size(cardWidth - 28, 38)
                };
                card.Controls.Add(lblReady);
            }

            return card;
        }

        // =====================================================================
        // XỬ LÝ DUYỆT ĐƠN TRỪ KHO & HỦY ĐƠN HOÀN KHO
        // =====================================================================

        private async Task ApproveOrderAsync(OrderDto order, RoundedButton triggerButton)
        {
            triggerButton.Enabled = false;
            string oldText = triggerButton.Text;
            triggerButton.Text = "Đang kiểm kho...";

            try
            {
                var req = new ApproveOrderRequest
                {
                    MaNV = AppSession.CurrentUser?.UserId ?? 0
                };

                var res = await ApiService.PostAsync<ApproveOrderRequest, OrderActionResultDto>(
                    $"api/pos/approve-order/{order.MaHD}", req);

                if (IsDisposed) return;

                if (!res.Success)
                {
                    MessageBox.Show(res.Message, $"Không thể duyệt đơn #{order.MaHD}",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string msg = res.Message;
                if (res.Data != null && res.Data.LowStockWarnings.Count > 0)
                {
                    string warnList = string.Join("\n• ", res.Data.LowStockWarnings.Select(w => w.Message));
                    msg += $"\n\nCẢNH BÁO TỒN KHO THẤP:\n• {warnList}";
                }

                MessageBox.Show(msg, $"Đã duyệt đơn #{order.MaHD}",
                    MessageBoxButtons.OK,
                    res.Data?.LowStockWarnings.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

                await LoadOrdersAsync();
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

        private async Task CancelOrderAsync(OrderDto order, bool isApprovedOrder, RoundedButton triggerButton)
        {
            string title = isApprovedOrder
                ? $"Hủy đơn #{order.MaHD} & Hoàn trả kho"
                : $"Từ chối đơn #{order.MaHD}";
            string hint = isApprovedOrder
                ? $"Đơn #{order.MaHD} đang ở quầy pha chế. Khi hủy, hệ thống sẽ TỰ ĐỘNG CỘNG HOÀN TRẢ toàn bộ nguyên liệu món & topping về kho.\nNhập lý do hủy đơn:"
                : $"Nhập lý do từ chối đơn #{order.MaHD} (tùy chọn):";

            using var dlg = new CancelReasonDialog(title, hint);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            triggerButton.Enabled = false;
            string oldText = triggerButton.Text;
            triggerButton.Text = "Đang xử lý...";

            try
            {
                var req = new CancelOrderRequest
                {
                    MaNV = AppSession.CurrentUser?.UserId ?? 0,
                    LyDo = dlg.Reason
                };

                var res = await ApiService.PostAsync<CancelOrderRequest, OrderActionResultDto>(
                    $"api/pos/cancel-order/{order.MaHD}", req);

                if (IsDisposed) return;

                if (!res.Success)
                {
                    MessageBox.Show(res.Message, "Hủy đơn thất bại",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                MessageBox.Show(res.Message, "Cập nhật đơn hàng thành công",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);

                await LoadOrdersAsync();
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
        // ĐỒNG BỘ SIGNALR REAL-TIME (AN TOÀN ĐA LUỒNG)
        // =====================================================================

        private void SubscribeSignalR()
        {
            SignalRService.OnNewOrderReceived += HandleNewOrderReceived;
            SignalRService.OnOrderStatusChanged += HandleOrderStatusChanged;
            SignalRService.OnPaymentSuccess += HandlePaymentSuccess;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SignalRService.OnNewOrderReceived -= HandleNewOrderReceived;
                SignalRService.OnOrderStatusChanged -= HandleOrderStatusChanged;
                SignalRService.OnPaymentSuccess -= HandlePaymentSuccess;
            }
            base.Dispose(disposing);
        }

        private void HandleNewOrderReceived(OrderDto order)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                SystemSounds.Beep.Play();
                await LoadOrdersAsync();
            });
        }

        private void HandleOrderStatusChanged(OrderStatusChangedEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                await LoadOrdersAsync();
            });
        }

        private void HandlePaymentSuccess(PaymentSuccessEvent evt)
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(async () =>
            {
                if (IsDisposed) return;
                await LoadOrdersAsync();
            });
        }

        // =====================================================================
        // HELPER ĐỊNH DẠNG & HỘP THOẠI NHẬP LÝ DO HỦY
        // =====================================================================

        private static string FormatOrderStatus(string status) => status switch
        {
            OrderStatus.ChoXacNhan => "Chờ duyệt",
            OrderStatus.DangPhaChe => "Đang pha chế",
            OrderStatus.DaHoanThanh => "Hoàn thành",
            OrderStatus.DaThanhToan => "Đã thanh toán",
            OrderStatus.DaHuy => "Đã hủy",
            _ => status
        };

        private static Color GetOrderAccent(string status) => status switch
        {
            OrderStatus.ChoXacNhan => CafeTheme.WarningAmber,
            OrderStatus.DangPhaChe => CafeTheme.InfoBlue,
            OrderStatus.DaHoanThanh => CafeTheme.SuccessGreen,
            OrderStatus.DaHuy => CafeTheme.DangerRed,
            _ => CafeTheme.TextSecondary
        };

        private sealed class CancelReasonDialog : Form
        {
            private readonly TextBox _txtReason;
            public string Reason => _txtReason.Text.Trim();

            public CancelReasonDialog(string title, string prompt)
            {
                Text = title;
                ClientSize = new Size(440, 238);
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                BackColor = CafeTheme.SurfaceWhite;
                Font = CafeTheme.FontBody(9.5f);

                var lblPrompt = new Label
                {
                    Text = prompt,
                    Font = CafeTheme.FontBody(9.2f),
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(20, 16),
                    Size = new Size(400, 62)
                };

                var pnlInput = new RoundedPanel
                {
                    Location = new Point(20, 84),
                    Size = new Size(400, 74),
                    BorderRadius = 9,
                    FillColor = CafeTheme.CreamBg,
                    BorderColor = CafeTheme.BorderNormal,
                    BorderThickness = 1f
                };

                _txtReason = new TextBox
                {
                    Multiline = true,
                    BorderStyle = BorderStyle.None,
                    BackColor = CafeTheme.CreamBg,
                    ForeColor = CafeTheme.TextPrimary,
                    Font = CafeTheme.FontBody(9.5f),
                    PlaceholderText = "VD: Khách đổi ý, hết nguyên liệu phụ...",
                    Location = new Point(10, 8),
                    Size = new Size(380, 58)
                };
                pnlInput.Controls.Add(_txtReason);

                var btnCancel = new RoundedButton
                {
                    Text = "Quay lại",
                    Location = new Point(208, 176),
                    Size = new Size(98, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.CreamBg,
                    HoverColor = CafeTheme.SoftInputBg,
                    BorderColor = CafeTheme.BorderNormal,
                    BorderThickness = 1f,
                    ForeColor = CafeTheme.TextPrimary,
                    Font = CafeTheme.FontBodyBold(9.3f)
                };
                btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

                var btnConfirm = new RoundedButton
                {
                    Text = "Xác nhận hủy",
                    Location = new Point(314, 176),
                    Size = new Size(106, 42),
                    BorderRadius = 9,
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 42, 42),
                    ForeColor = Color.White,
                    Font = CafeTheme.FontBodyBold(9.3f)
                };
                btnConfirm.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };

                Controls.AddRange(new Control[] { lblPrompt, pnlInput, btnCancel, btnConfirm });
                AcceptButton = btnConfirm;
                CancelButton = btnCancel;
            }
        }
    }
}