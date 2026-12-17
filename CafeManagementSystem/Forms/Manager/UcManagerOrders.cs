using CafeManagementSystem.Forms.Admin;
using CafeManagementSystem.Services;
using CafeManagementSystem.UI;
using CafeShared.Constants;
using CafeShared.DTOs;

namespace CafeManagementSystem.Forms.Manager
{
    public class UcManagerOrders : UserControl
    {
        private RoundedButton btnTabPending = null!, btnTabBrewing = null!, btnTabDone = null!;
        private FlowLayoutPanel flpOrders = null!;
        private string _activeFilter = OrderStatus.ChoXacNhan;
        private List<OrderDto> _allOrders = new();
        private bool _isRefreshing;
        private bool _pendingRefresh;

        public event Action? DataMutated;

        public UcManagerOrders()
        {
            DoubleBuffered = true;
            BuildUI();
            Load += async (s, e) => await RefreshAsync();
        }

        private void BuildUI()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;
            BackColor = CafeTheme.CreamBg;
            Font = CafeTheme.FontBody(10f);

            var header = AdminUiHelper.CreatePageHeader(
                "XỬ LÝ & DUYỆT ĐƠN HÀNG TẠI QUẦY",
                "Tiếp nhận, xác nhận đơn đặt món và điều phối trực tiếp xuống quầy pha chế");

            var hdrRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 650,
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

            btnTabDone = AdminUiHelper.CreateTabButton("Đã hoàn thành (0)", false);
            btnTabDone.Size = new Size(168, 36);
            btnTabDone.Margin = new Padding(6, 0, 0, 0);
            btnTabDone.Click += (s, e) => SwitchFilter(OrderStatus.DaHoanThanh);

            btnTabBrewing = AdminUiHelper.CreateTabButton("Đang pha chế (0)", false);
            btnTabBrewing.Size = new Size(168, 36);
            btnTabBrewing.Margin = new Padding(6, 0, 0, 0);
            btnTabBrewing.Click += (s, e) => SwitchFilter(OrderStatus.DangPhaChe);

            btnTabPending = AdminUiHelper.CreateTabButton("Chờ xác nhận (0)", true);
            btnTabPending.Size = new Size(176, 36);
            btnTabPending.Margin = new Padding(6, 0, 0, 0);
            btnTabPending.Click += (s, e) => SwitchFilter(OrderStatus.ChoXacNhan);

            hdrRight.Controls.AddRange(new Control[] { btnRefresh, btnTabDone, btnTabBrewing, btnTabPending });
            header.Controls.Add(hdrRight);

            flpOrders = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(20, 16, 20, 16),
                BackColor = CafeTheme.CreamBg
            };

            Controls.Add(flpOrders);
            Controls.Add(header);

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void SwitchFilter(string status)
        {
            _activeFilter = status;
            AdminUiHelper.SetTabButtonState(btnTabPending, status == OrderStatus.ChoXacNhan);
            AdminUiHelper.SetTabButtonState(btnTabBrewing, status == OrderStatus.DangPhaChe);
            AdminUiHelper.SetTabButtonState(btnTabDone, status == OrderStatus.DaHoanThanh);
            RenderOrders();
        }

        public async Task RefreshAsync()
        {
            if (_isRefreshing)
            {
                _pendingRefresh = true;
                return;
            }
            _isRefreshing = true;
            try
            {
                do
                {
                    _pendingRefresh = false;
                    var res = await ApiService.GetAsync<List<OrderDto>>("api/orders/active");
                    if (IsDisposed || !IsHandleCreated) return;
                    if (res.Success && res.Data != null)
                    {
                        _allOrders = res.Data;
                        int cPending = _allOrders.Count(o => o.TrangThaiDon == OrderStatus.ChoXacNhan);
                        int cBrewing = _allOrders.Count(o => o.TrangThaiDon == OrderStatus.DangPhaChe);
                        int cDone = _allOrders.Count(o => o.TrangThaiDon == OrderStatus.DaHoanThanh);

                        btnTabPending.Text = $"Chờ xác nhận ({cPending})";
                        btnTabBrewing.Text = $"Đang pha chế ({cBrewing})";
                        btnTabDone.Text = $"Đã hoàn thành ({cDone})";

                        RenderOrders();
                    }
                }
                while (_pendingRefresh && !IsDisposed && IsHandleCreated);
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        private void RenderOrders()
        {
            flpOrders.SuspendLayout();
            CafeTheme.DisposeChildren(flpOrders);

            var filtered = _allOrders.Where(o => o.TrangThaiDon == _activeFilter).ToList();
            if (filtered.Count == 0)
            {
                var emptyCard = new RoundedPanel
                {
                    Size = new Size(520, 120),
                    Margin = new Padding(6),
                    BorderRadius = 14,
                    FillColor = Color.White,
                    BorderColor = CafeTheme.BorderNormal
                };
                emptyCard.Controls.Add(new Label
                {
                    Text = "Hiện không có đơn hàng nào trong trạng thái này.\nĐơn mới từ khách hàng tại bàn sẽ tự động hiển thị ngay tại đây.",
                    Font = CafeTheme.FontBody(10f),
                    ForeColor = CafeTheme.TextSecondary,
                    Location = new Point(22, 34),
                    Size = new Size(476, 56)
                });
                flpOrders.Controls.Add(emptyCard);
            }
            else
            {
                foreach (var order in filtered)
                    flpOrders.Controls.Add(CreateOrderCard(order));
            }

            flpOrders.ResumeLayout();
        }

        private Control CreateOrderCard(OrderDto order)
        {
            int S(int px) => CafeTheme.Scale(this, px);

            var (accent, statusTone) = order.TrangThaiDon switch
            {
                OrderStatus.ChoXacNhan => (CafeTheme.WarningAmber, CafeTheme.SemanticTone.Warning),
                OrderStatus.DangPhaChe => (CafeTheme.InfoBlue, CafeTheme.SemanticTone.Info),
                _ => (CafeTheme.SuccessGreen, CafeTheme.SemanticTone.Success)
            };

            int cardW = S(420);
            int pad = S(16);
            int innerW = cardW - pad * 2;
            int priceW = S(104);
            int titleW = innerW - priceW - S(8);

            var itemFont = CafeTheme.FontBodyBold(9.8f);
            var noteFont = CafeTheme.FontSmall(8.5f);
            var measured = new List<(OrderItemDto Item, int TitleH, int NoteH)>();
            int itemsHeight = 0;
            foreach (var it in order.Items)
            {
                int tH = Math.Max(S(24), TextRenderer.MeasureText($"• {it.TenMon}  x{it.SoLuong}", itemFont, new Size(titleW, 0), TextFormatFlags.WordBreak).Height + S(2));
                int nH = string.IsNullOrWhiteSpace(it.GhiChu)
                    ? 0
                    : Math.Max(S(22), TextRenderer.MeasureText(it.GhiChu, noteFont, new Size(innerW - S(4), 0), TextFormatFlags.WordBreak).Height + S(2));
                measured.Add((it, tH, nH));
                itemsHeight += tH + nH + S(6);
            }

            int cardH = Math.Max(S(258), S(186) + itemsHeight);

            var card = new RoundedPanel
            {
                Size = new Size(cardW, cardH),
                Margin = new Padding(0, 0, S(16), S(16)),
                BorderRadius = S(14),
                FillColor = Color.White,
                BorderColor = CafeTheme.BorderNormal,
                TopAccentColor = accent,
                TopAccentHeight = S(8)
            };

            bool isTakeaway = order.LoaiDon == OrderTypes.MangVe || !order.MaBan.HasValue;
            string placeLabel = isTakeaway ? "MANG VỀ" : order.TenBan;

            card.Controls.Add(new Label
            {
                Text = $"Đơn #{order.MaHD}  •  {placeLabel}",
                Font = CafeTheme.FontHeading(12f),
                ForeColor = isTakeaway ? CafeTheme.CoffeePrimary : CafeTheme.EspressoDark,
                Location = new Point(pad, S(18)),
                Size = new Size(innerW - S(112), S(28)),
                AutoEllipsis = true
            });

            var badge = new PillBadge
            {
                Text = $"{order.NgayLap:HH:mm:ss}",
                Location = new Point(cardW - pad - S(104), S(18)),
                Size = new Size(S(104), S(28))
            };
            badge.ApplyTone(statusTone);
            card.Controls.Add(badge);

            string etaPart = (order.TrangThaiDon == OrderStatus.ChoXacNhan || order.TrangThaiDon == OrderStatus.DangPhaChe) && order.ThoiGianDuKienPhut > 0
                ? $"  •  ~{order.ThoiGianDuKienPhut}p (xong {(order.ThoiGianDuKienXong ?? order.NgayLap.AddMinutes(order.ThoiGianDuKienPhut)):HH:mm})"
                : "";

            card.Controls.Add(new Label
            {
                Text = $"Khách: {order.TenKH ?? "Khách lẻ"}  •  {order.Items.Sum(x => x.SoLuong)} món{etaPart}",
                Font = CafeTheme.FontSmall(8.8f),
                ForeColor = CafeTheme.TextSecondary,
                Location = new Point(pad, S(48)),
                Size = new Size(innerW, S(22)),
                AutoEllipsis = true
            });

            card.Controls.Add(new Panel { Location = new Point(pad, S(74)), Size = new Size(innerW, 1), BackColor = CafeTheme.BorderNormal });

            int iy = S(82);
            foreach (var (item, tH, nH) in measured)
            {
                card.Controls.Add(new Label
                {
                    Text = $"• {item.TenMon}  x{item.SoLuong}",
                    Font = itemFont,
                    ForeColor = CafeTheme.TextPrimary,
                    Location = new Point(pad, iy),
                    Size = new Size(titleW, tH)
                });
                card.Controls.Add(new Label
                {
                    Text = $"{item.ThanhTien:N0} đ",
                    Font = CafeTheme.FontBodyBold(9.2f),
                    ForeColor = CafeTheme.CoffeePrimary,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(cardW - pad - priceW, iy),
                    Size = new Size(priceW, tH)
                });
                iy += tH;

                if (nH > 0)
                {
                    card.Controls.Add(new Label
                    {
                        Text = $"   {item.GhiChu}",
                        Font = noteFont,
                        ForeColor = CafeTheme.TextSecondary,
                        Location = new Point(pad + S(2), iy),
                        Size = new Size(innerW - S(2), nH)
                    });
                    iy += nH;
                }
                iy += S(6);
            }

            card.Controls.Add(new Panel { Location = new Point(pad, cardH - S(96)), Size = new Size(innerW, 1), BackColor = CafeTheme.BorderNormal });

            card.Controls.Add(new Label
            {
                Text = $"Tổng đơn: {order.TongTien:N0} đ",
                Font = CafeTheme.FontHeading(11.5f),
                ForeColor = CafeTheme.CoffeePrimary,
                Location = new Point(pad, cardH - S(88)),
                Size = new Size(innerW, S(28))
            });

            int btnY = cardH - S(54);
            if (order.TrangThaiDon == OrderStatus.ChoXacNhan)
            {
                int rejectW = S(136);
                int approveW = innerW - rejectW - S(8);

                var btnApprove = new RoundedButton
                {
                    Text = "DUYỆT ĐƠN & GỬI KDS",
                    Location = new Point(pad, btnY),
                    Size = new Size(approveW, S(42)),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    Font = CafeTheme.FontBodyBold(9.3f)
                };
                btnApprove.Click += async (s, e) => await ApproveOrderAsync(order, btnApprove);

                var btnReject = new RoundedButton
                {
                    Text = "Từ chối đơn",
                    Location = new Point(cardW - pad - rejectW, btnY),
                    Size = new Size(rejectW, S(42)),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48),
                    Font = CafeTheme.FontBodyBold(9.2f)
                };
                btnReject.Click += async (s, e) => await RejectOrderAsync(order, btnReject);

                card.Controls.AddRange(new Control[] { btnApprove, btnReject });
            }
            else if (order.TrangThaiDon == OrderStatus.DangPhaChe)
            {
                int payW = S(156);
                int rbW = innerW - payW - S(8);

                var btnRollback = new RoundedButton
                {
                    Text = "Hủy & Hoàn kho (Rollback)",
                    Location = new Point(pad, btnY),
                    Size = new Size(rbW, S(42)),
                    NormalColor = CafeTheme.DangerRed,
                    HoverColor = Color.FromArgb(175, 48, 48),
                    Font = CafeTheme.FontBodyBold(9f)
                };
                btnRollback.Click += async (s, e) => await CancelApprovedAsync(order, btnRollback);

                var btnPay = new RoundedButton
                {
                    Text = isTakeaway ? "Thanh toán đơn" : "Thanh toán bàn",
                    Location = new Point(cardW - pad - payW, btnY),
                    Size = new Size(payW, S(42)),
                    NormalColor = CafeTheme.InfoBlue,
                    HoverColor = Color.FromArgb(32, 86, 145),
                    Font = CafeTheme.FontBodyBold(9.2f)
                };
                btnPay.Click += async (s, e) => await OpenPaymentAsync(order.MaBan, order.MaHD);

                card.Controls.AddRange(new Control[] { btnRollback, btnPay });
            }
            else
            {
                string payLabel = isTakeaway ? $"THANH TOÁN ĐƠN #{order.MaHD} (MANG VỀ)" : $"THANH TOÁN {order.TenBan.ToUpper()} & IN BILL";
                var btnPay = new RoundedButton
                {
                    Text = payLabel,
                    Location = new Point(pad, btnY),
                    Size = new Size(innerW, S(42)),
                    NormalColor = CafeTheme.SuccessGreen,
                    HoverColor = CafeTheme.SuccessHover,
                    Font = CafeTheme.FontBodyBold(9.5f)
                };
                btnPay.Click += async (s, e) => await OpenPaymentAsync(order.MaBan, order.MaHD);
                card.Controls.Add(btnPay);
            }

            return card;
        }

        private async Task ApproveOrderAsync(OrderDto order, RoundedButton btn)
        {
            btn.Enabled = false;
            btn.Text = "Đang trừ kho...";
            try
            {
                var res = await ApiService.PostAsync<ApproveOrderRequest, OrderApprovalResultDto>(
                    $"api/orders/approve/{order.MaHD}",
                    new ApproveOrderRequest { MaNV = AppSession.CurrentUser?.UserId });

                if (!res.Success)
                {
                    NotificationService.Push("Không thể duyệt đơn", res.Message, NotificationKind.Warning, "orders");
                    return;
                }

                NotificationService.Push($"Đã duyệt đơn #{order.MaHD}", res.Message, NotificationKind.Success, "orders");
                await RefreshAsync();
                DataMutated?.Invoke();
            }
            finally
            {
                if (!btn.IsDisposed)
                {
                    btn.Enabled = true;
                    btn.Text = "DUYỆT ĐƠN & GỬI KDS";
                }
            }
        }

        private async Task RejectOrderAsync(OrderDto order, RoundedButton btn)
        {
            if (MessageBox.Show(FindForm(), $"Từ chối đơn #{order.MaHD} ({order.TenBan}) và báo về máy Khách hàng?",
                "Xác nhận từ chối đơn", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            btn.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<RejectOrderRequest, string>($"api/orders/reject/{order.MaHD}", new RejectOrderRequest
                {
                    MaNV = AppSession.CurrentUser?.UserId,
                    LyDo = "Nguyên liệu tạm hết hoặc không thể phục vụ lúc này"
                });
                NotificationService.Push(
                    res.Success ? $"Đã từ chối đơn #{order.MaHD}" : "Lỗi từ chối đơn",
                    res.Message,
                    res.Success ? NotificationKind.Info : NotificationKind.Warning,
                    "orders");

                if (res.Success)
                {
                    await RefreshAsync();
                    DataMutated?.Invoke();
                }
            }
            finally
            {
                if (!btn.IsDisposed) btn.Enabled = true;
            }
        }

        private async Task CancelApprovedAsync(OrderDto order, RoundedButton btn)
        {
            if (MessageBox.Show(
                FindForm(),
                $"Hủy đơn #{order.MaHD} ({order.TenBan}) đang pha chế?\n\nHệ thống sẽ tự động cộng hoàn trả (Rollback) toàn bộ nguyên liệu đã trừ ngược lại vào kho và gỡ đơn khỏi KDS.",
                "Xác nhận Hủy & Hoàn kho (Rollback)", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            btn.Enabled = false;
            try
            {
                var res = await ApiService.PostAsync<RejectOrderRequest, string>($"api/orders/cancel-approved/{order.MaHD}", new RejectOrderRequest
                {
                    MaNV = AppSession.CurrentUser?.UserId,
                    LyDo = "Quầy hủy đơn và hoàn kho"
                });

                NotificationService.Push(
                    res.Success ? $"Đã hủy & hoàn kho đơn #{order.MaHD}" : "Không thể hủy đơn",
                    res.Message,
                    res.Success ? NotificationKind.Info : NotificationKind.Warning,
                    "orders");

                if (res.Success)
                {
                    await RefreshAsync();
                    DataMutated?.Invoke();
                }
            }
            finally
            {
                if (!btn.IsDisposed) btn.Enabled = true;
            }
        }

        private async Task OpenPaymentAsync(int? maBan, int maHD)
        {
            using var dlg = maBan.HasValue
                ? new FrmPaymentDialog(maBan.Value)
                : new FrmPaymentDialog(null, maHD);
            dlg.ShowDialog(FindForm());
            await RefreshAsync();
            DataMutated?.Invoke();
        }
    }
}
