using CafeShared.Constants;
using CafeShared.DTOs;
using System.Drawing.Printing;

namespace CafeManagementSystem.Services
{
    public static class ReceiptPrintService
    {
        public static void ShowPrintPreview(CheckoutResultDto receipt, IWin32Window? owner = null)
        {
            try
            {
                using var doc = CreatePrintDocument(receipt);
                using var preview = new PrintPreviewDialog
                {
                    Document = doc,
                    Width = 520,
                    Height = 740,
                    StartPosition = FormStartPosition.CenterParent,
                    Text = $"Xem trước hóa đơn 80mm — #{receipt.PrimaryOrderId}"
                };

                if (owner != null)
                    preview.ShowDialog(owner);
                else
                    preview.ShowDialog();
            }
            catch (Exception ex)
            {
                string errMsg = $"Không thể mở xem trước in hóa đơn: {ex.Message}\n\nHãy kiểm tra máy in mặc định hoặc dịch vụ Print Spooler trên Windows.";
                if (owner != null)
                    MessageBox.Show(owner, errMsg, "Lỗi in hóa đơn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                    MessageBox.Show(errMsg, "Lỗi in hóa đơn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static PrintDocument CreatePrintDocument(CheckoutResultDto receipt)
        {
            // Khổ giấy nhiệt 80mm (315 = 3.15 inch ~ 80mm)
            int estimatedHeight = 480 + receipt.Items.Count * 68;
            var doc = new PrintDocument
            {
                DocumentName = $"HoaDon_TheUITCoffee_{receipt.PrimaryOrderId}"
            };
            doc.DefaultPageSettings.PaperSize = new PaperSize("Thermal80mm", 315, Math.Max(520, estimatedHeight));
            doc.DefaultPageSettings.Margins = new Margins(12, 12, 14, 14);

            doc.PrintPage += (s, e) =>
            {
                if (e.Graphics == null) return;
                DrawReceipt(e.Graphics, e.PageBounds.Width, receipt);
                e.HasMorePages = false;
            };

            return doc;
        }

        private static void DrawReceipt(Graphics g, int pageWidth, CheckoutResultDto r)
        {
            const int left = 12;
            int width = pageWidth - 24;
            float y = 14;

            using var fBrand = new Font("Segoe UI", 13f, FontStyle.Bold);
            using var fTitle = new Font("Segoe UI", 10f, FontStyle.Bold);
            using var fBody = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var fBold = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var fSmall = new Font("Segoe UI", 7.6f, FontStyle.Regular);
            using var fTotal = new Font("Segoe UI", 10.5f, FontStyle.Bold);

            using var brush = new SolidBrush(Color.Black);
            using var grayBrush = new SolidBrush(Color.FromArgb(80, 80, 80));
            using var dashPen = new Pen(Color.Black, 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };

            using var centerFmt = new StringFormat { Alignment = StringAlignment.Center };
            using var rightFmt = new StringFormat { Alignment = StringAlignment.Far };

            // Header quán
            g.DrawString("THE UIT COFFEE", fBrand, brush, new RectangleF(left, y, width, 24), centerFmt);
            y += 22;
            g.DrawString("Khu phố 6, P. Linh Trung, TP. Thủ Đức", fSmall, grayBrush, new RectangleF(left, y, width, 16), centerFmt);
            y += 15;
            g.DrawString("Hotline: 0901 000 001 • WiFi: TheUITCoffee", fSmall, grayBrush, new RectangleF(left, y, width, 16), centerFmt);
            y += 20;

            g.DrawLine(dashPen, left, y, left + width, y);
            y += 8;

            g.DrawString("HÓA ĐƠN THANH TOÁN", fTitle, brush, new RectangleF(left, y, width, 20), centerFmt);
            y += 22;

            // Thông tin hóa đơn
            string orderIdsDisplay = r.PaidOrderIds.Count > 1
                ? $"#{r.PrimaryOrderId} ({string.Join(", ", r.PaidOrderIds.Select(x => "#" + x))})"
                : $"#{r.PrimaryOrderId}";
            DrawKeyValue(g, left, width, ref y, fBody, fBold, brush, "Mã HĐ:", orderIdsDisplay);
            DrawKeyValue(g, left, width, ref y, fBody, fBold, brush, r.LoaiDon == OrderTypes.MangVe ? "Hình thức:" : "Bàn:", r.TenBan);
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Ngày giờ:", r.NgayThanhToan.ToString("dd/MM/yyyy HH:mm:ss"));
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Thu ngân:", r.ThuNgan);
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Khách hàng:", r.KhachHang);

            y += 4;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 7;

            // Tiêu đề cột món
            g.DrawString("Món / Tùy chọn", fBold, brush, left, y);
            g.DrawString("SL", fBold, brush, new RectangleF(left + 165, y, 32, 16), rightFmt);
            g.DrawString("T.Tiền", fBold, brush, new RectangleF(left + 200, y, width - 200, 16), rightFmt);
            y += 18;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 6;

            // Chi tiết món
            foreach (var item in r.Items)
            {
                var nameRect = new RectangleF(left, y, 164, 40);
                SizeF nameSize = g.MeasureString(item.TenMon, fBold, 164);
                g.DrawString(item.TenMon, fBold, brush, nameRect);
                g.DrawString(item.SoLuong.ToString(), fBody, brush, new RectangleF(left + 165, y, 32, 18), rightFmt);
                g.DrawString($"{item.ThanhTien:N0}", fBold, brush, new RectangleF(left + 200, y, width - 200, 18), rightFmt);
                y += Math.Max(16, nameSize.Height + 2);

                if (!string.IsNullOrWhiteSpace(item.GhiChu))
                {
                    SizeF noteSize = g.MeasureString(item.GhiChu, fSmall, width - 8);
                    g.DrawString(item.GhiChu, fSmall, grayBrush, new RectangleF(left + 6, y, width - 8, noteSize.Height + 2));
                    y += noteSize.Height + 4;
                }
                else
                {
                    y += 3;
                }
            }

            y += 3;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 8;

            // Tổng hợp tiền
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Tạm tính:", $"{r.TamTinh:N0} đ");

            if (r.GiamVoucher > 0)
                DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, $"Voucher ({r.MaKM}):", $"-{r.GiamVoucher:N0} đ");

            if (r.GiamDiem > 0)
                DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, $"Đổi {r.DiemDaDung} điểm CRM:", $"-{r.GiamDiem:N0} đ");

            y += 4;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 8;

            g.DrawString("TỔNG THANH TOÁN:", fTotal, brush, left, y);
            g.DrawString($"{r.TongThanhToan:N0} đ", fTotal, brush, new RectangleF(left, y, width, 22), rightFmt);
            y += 24;

            string methodText = r.PhuongThucTT switch
            {
                "VietQR" => !string.IsNullOrWhiteSpace(r.BankName)
                    ? $"Chuyển khoản VietQR ({r.BankName})"
                    : "Chuyển khoản VietQR",
                "VNPAY" => "Chuyển khoản VNPAY QR",
                _ => "Tiền mặt"
            };
            DrawKeyValue(g, left, width, ref y, fBody, fBold, brush, "Phương thức:", methodText);

            if (r.PhuongThucTT == "TienMat")
            {
                DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Tiền khách đưa:", $"{r.TienKhachDua:N0} đ");
                DrawKeyValue(g, left, width, ref y, fBody, fBold, brush, "Tiền thối lại:", $"{r.TienThoi:N0} đ");
            }
            else if (!string.IsNullOrWhiteSpace(r.MaGiaoDich))
            {
                DrawKeyValue(g, left, width, ref y, fSmall, fSmall, brush, "Mã giao dịch:", r.MaGiaoDich);
            }

            if (r.DiemCongThem > 0 || r.TongDiemMoi > 0)
            {
                y += 4;
                g.DrawLine(dashPen, left, y, left + width, y);
                y += 7;
                DrawKeyValue(g, left, width, ref y, fSmall, fBold, brush, "Điểm cộng thêm:", $"+{r.DiemCongThem} điểm");
                DrawKeyValue(g, left, width, ref y, fSmall, fBody, brush, "Tổng điểm / Hạng:", $"{r.TongDiemMoi} điểm ({r.HangThanhVienMoi ?? "Thành viên"})");
            }

            y += 10;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 10;
            g.DrawString("Cảm ơn Quý khách và hẹn gặp lại!", fBold, brush, new RectangleF(left, y, width, 18), centerFmt);
            y += 16;
            g.DrawString("Hóa đơn in từ Hệ thống POS The UIT Coffee", fSmall, grayBrush, new RectangleF(left, y, width, 16), centerFmt);
        }

        private static void DrawKeyValue(
            Graphics g,
            int left,
            int width,
            ref float y,
            Font keyFont,
            Font valFont,
            Brush brush,
            string key,
            string val)
        {
            using var rightFmt = new StringFormat { Alignment = StringAlignment.Far };
            g.DrawString(key, keyFont, brush, left, y);
            g.DrawString(val, valFont, brush, new RectangleF(left + 90, y, width - 90, 18), rightFmt);
            y += 17;
        }

        // ==================== PHIẾU GIAO CA / Z-REPORT 80MM ====================

        public static void ShowZReportPrintPreview(ShiftReconciliationDto report, IWin32Window? owner = null)
        {
            try
            {
                using var doc = CreateZReportPrintDocument(report);
                using var preview = new PrintPreviewDialog
                {
                    Document = doc,
                    Width = 540,
                    Height = 760,
                    StartPosition = FormStartPosition.CenterParent,
                    Text = $"Xem trước Phiếu Giao Ca (Z-Report 80mm) — #GC-{report.MaGiaoCa:D4}"
                };

                if (owner != null)
                    preview.ShowDialog(owner);
                else
                    preview.ShowDialog();
            }
            catch (Exception ex)
            {
                string errMsg = $"Không thể mở xem trước in phiếu Z-Report: {ex.Message}\n\nHãy kiểm tra máy in mặc định hoặc dịch vụ Print Spooler trên Windows.";
                if (owner != null)
                    MessageBox.Show(owner, errMsg, "Lỗi in Z-Report", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                    MessageBox.Show(errMsg, "Lỗi in Z-Report", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static PrintDocument CreateZReportPrintDocument(ShiftReconciliationDto report)
        {
            int extraHeight = string.IsNullOrWhiteSpace(report.GhiChu) ? 0 : 48;
            var doc = new PrintDocument
            {
                DocumentName = $"ZReport_TheUITCoffee_GC{report.MaGiaoCa:D4}"
            };
            doc.DefaultPageSettings.PaperSize = new PaperSize("Thermal80mm", 315, 680 + extraHeight);
            doc.DefaultPageSettings.Margins = new Margins(12, 12, 14, 14);

            doc.PrintPage += (s, e) =>
            {
                if (e.Graphics == null) return;
                DrawZReport(e.Graphics, e.PageBounds.Width, report);
                e.HasMorePages = false;
            };

            return doc;
        }

        private static void DrawZReport(Graphics g, int pageWidth, ShiftReconciliationDto r)
        {
            const int left = 12;
            int width = pageWidth - 24;
            float y = 14;

            using var fBrand = new Font("Segoe UI", 13f, FontStyle.Bold);
            using var fTitle = new Font("Segoe UI", 10f, FontStyle.Bold);
            using var fBody = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var fBold = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var fSmall = new Font("Segoe UI", 7.6f, FontStyle.Regular);
            using var fTotal = new Font("Segoe UI", 10.2f, FontStyle.Bold);

            using var brush = new SolidBrush(Color.Black);
            using var grayBrush = new SolidBrush(Color.FromArgb(80, 80, 80));
            using var dashPen = new Pen(Color.Black, 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            using var centerFmt = new StringFormat { Alignment = StringAlignment.Center };
            using var rightFmt = new StringFormat { Alignment = StringAlignment.Far };

            // Header cửa hàng
            g.DrawString("THE UIT COFFEE", fBrand, brush, new RectangleF(left, y, width, 24), centerFmt);
            y += 22;
            g.DrawString("Khu phố 6, P. Linh Trung, TP. Thủ Đức", fSmall, grayBrush, new RectangleF(left, y, width, 16), centerFmt);
            y += 18;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 8;

            g.DrawString("PHIẾU GIAO CA (Z-REPORT)", fTitle, brush, new RectangleF(left, y, width, 20), centerFmt);
            y += 20;
            string statusTag = r.TrangThai == "DaChot" ? "ĐÃ CHỐT BIÊN BẢN" : "TẠM TÍNH (ĐANG MỞ)";
            g.DrawString($"Mã biên bản: #GC-{r.MaGiaoCa:D4} • {statusTag}", fSmall, grayBrush, new RectangleF(left, y, width, 16), centerFmt);
            y += 18;

            // Thông tin ca trực
            DrawKeyValue(g, left, width, ref y, fBody, fBold, brush, "Ca làm việc:", r.TenCa);
            DrawKeyValue(g, left, width, ref y, fBody, fBold, brush, "Nhân viên:", r.TenNV);
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Mở ca lúc:", r.ThoiGianMo.ToString("dd/MM/yyyy HH:mm"));
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Chốt ca lúc:", r.ThoiGianDong.HasValue ? r.ThoiGianDong.Value.ToString("dd/MM/yyyy HH:mm") : "Đang mở");
            if (!string.IsNullOrWhiteSpace(r.NguoiNhanCa))
                DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Người nhận ca:", r.NguoiNhanCa);

            y += 4;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 7;

            // Doanh thu theo phương thức thanh toán
            g.DrawString("I. DOANH THU THEO PHƯƠNG THỨC", fBold, brush, left, y);
            y += 18;
            string cashLabel = r.SoDonTienMat > 0 ? $"Tiền mặt ({r.SoDonTienMat} đơn):" : "Tiền mặt:";
            string qrLabel = r.SoDonVietQR > 0 ? $"VietQR ({r.SoDonVietQR} đơn):" : "VietQR:";
            string vnPayLabel = r.SoDonVnPay > 0 ? $"VNPAY ({r.SoDonVnPay} đơn):" : "VNPAY:";

            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, cashLabel, $"{r.DoanhThuTienMat:N0} đ");
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, qrLabel, $"{r.DoanhThuVietQR:N0} đ");
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, vnPayLabel, $"{r.DoanhThuVnPay:N0} đ");
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Tổng giảm giá:", $"-{r.TongGiamGia:N0} đ");
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Đơn thành công / Hủy:", $"{r.SoDonDaThanhToan} / {r.SoDonHuy}");

            y += 3;
            g.DrawString("TỔNG DOANH THU CA:", fTotal, brush, left, y);
            g.DrawString($"{r.TongDoanhThu:N0} đ", fTotal, brush, new RectangleF(left, y, width, 20), rightFmt);
            y += 22;

            g.DrawLine(dashPen, left, y, left + width, y);
            y += 7;

            // Đối soát két tiền mặt
            g.DrawString("II. ĐỐI SOÁT KÉT TIỀN MẶT", fBold, brush, left, y);
            y += 18;
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "Quỹ tiền lẻ đầu ca:", $"{r.QuyDauCa:N0} đ");
            DrawKeyValue(g, left, width, ref y, fBody, fBody, brush, "(+) Thu tiền mặt:", $"{r.DoanhThuTienMat:N0} đ");
            DrawKeyValue(g, left, width, ref y, fBold, fBold, brush, "(=) Tiền mặt kỳ vọng:", $"{r.TienMatKyVong:N0} đ");

            if (r.TienMatThucTe.HasValue)
            {
                DrawKeyValue(g, left, width, ref y, fBold, fBold, brush, "Tiền mặt thực đếm:", $"{r.TienMatThucTe.Value:N0} đ");
                decimal diff = r.ChenhLech ?? (r.TienMatThucTe.Value - r.TienMatKyVong);
                string diffStr = diff == 0m
                    ? "0 đ (KHỚP QUỸ)"
                    : (diff > 0m ? $"+{diff:N0} đ (THỪA)" : $"{diff:N0} đ (THIẾU)");
                y += 2;
                g.DrawString("CHÊNH LỆCH:", fTotal, brush, left, y);
                g.DrawString(diffStr, fTotal, brush, new RectangleF(left, y, width, 20), rightFmt);
                y += 22;
            }

            if (!string.IsNullOrWhiteSpace(r.GhiChu))
            {
                y += 3;
                g.DrawLine(dashPen, left, y, left + width, y);
                y += 6;
                string noteText = $"Ghi chú: {r.GhiChu}";
                SizeF ns = g.MeasureString(noteText, fSmall, width);
                g.DrawString(noteText, fSmall, grayBrush, new RectangleF(left, y, width, ns.Height + 4));
                y += ns.Height + 6;
            }

            y += 8;
            g.DrawLine(dashPen, left, y, left + width, y);
            y += 12;

            // Khu vực ký tên
            int half = width / 2;
            g.DrawString("Thu ngân giao ca", fBold, brush, new RectangleF(left, y, half, 16), centerFmt);
            g.DrawString("Người nhận / Quản lý", fBold, brush, new RectangleF(left + half, y, half, 16), centerFmt);
            y += 16;
            g.DrawString("(Ký, ghi rõ họ tên)", fSmall, grayBrush, new RectangleF(left, y, half, 14), centerFmt);
            g.DrawString("(Ký, ghi rõ họ tên)", fSmall, grayBrush, new RectangleF(left + half, y, half, 14), centerFmt);
            y += 42;
            g.DrawString($"In lúc {DateTime.Now:dd/MM/yyyy HH:mm:ss} • The UIT Coffee POS", fSmall, grayBrush, new RectangleF(left, y, width, 14), centerFmt);
        }
    }
}
