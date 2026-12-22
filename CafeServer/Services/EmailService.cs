using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace CafeServer.Services
{
    public class EmailService
    {
        private readonly IConfiguration _config;
        private readonly IHostEnvironment? _env;
        private static readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        public EmailService(IConfiguration config, IHostEnvironment? env = null)
        {
            _config = config;
            _env = env;
        }

        public async Task<(bool Success, string Message)> SendOtpEmailAsync(string toEmail, string otp, string loaiOtp)
        {
            bool enableRealEmail = _config.GetValue<bool>("SmtpSettings:EnableRealEmail", false);
            var senderName = (_config["SmtpSettings:SenderName"] ?? "The UIT Coffee").Trim();
            var senderEmail = (_config["SmtpSettings:SenderEmail"] ?? "").Trim();
            var brevoApiKey = (_config["SmtpSettings:BrevoApiKey"] ?? "").Trim();
            var webhookUrl = (_config["SmtpSettings:WebhookUrl"] ?? "").Trim();
            var webhookSecret = (_config["SmtpSettings:WebhookSecret"] ?? "").Trim();

            if (!enableRealEmail)
            {
                if (_env?.IsProduction() == true)
                {
                    return (false, "Chức năng gửi email OTP hiện đang tắt trên máy chủ Production (SmtpSettings:EnableRealEmail = false).");
                }

                Console.WriteLine($"[OTP DEV MODE] Loai={loaiOtp} | Email={toEmail.Trim()} | OTP={otp} (Hieu luc 2 phut)");
                return (true, $"[Chế độ Local/Dev] Mã OTP của bạn là: {otp} (tắt gửi email thật vì SmtpSettings:EnableRealEmail = false).");
            }

            var (subject, html, text) = BuildOtpContent(senderName, otp, loaiOtp);

            // 1. Ưu tiên Brevo HTTPS API (cổng 443 — không bao giờ bị Render Free chặn như SMTP 587/465)
            if (!string.IsNullOrWhiteSpace(brevoApiKey))
            {
                if (string.IsNullOrWhiteSpace(senderEmail))
                    return (false, "Chưa cấu hình SmtpSettings__SenderEmail để gửi qua Brevo API.");

                return await SendViaBrevoApiAsync(brevoApiKey, senderName, senderEmail, toEmail.Trim(), subject, html, text, loaiOtp);
            }

            // 2. Ưu tiên Google Apps Script HTTPS Bridge (cổng 443 — dùng trực tiếp Gmail của bạn, 0đ, không cần tạo tài khoản ngoài)
            if (!string.IsNullOrWhiteSpace(webhookUrl))
            {
                return await SendViaWebhookAsync(webhookUrl, webhookSecret, senderName, toEmail.Trim(), subject, html, text, loaiOtp);
            }

            // 3. Fallback: SMTP trực tiếp qua MailKit (dùng cho Localhost hoặc VPS không chặn cổng 587/465)
            var host = (_config["SmtpSettings:Host"] ?? "smtp.gmail.com").Trim();
            var port = _config.GetValue<int>("SmtpSettings:Port", 587);
            var appPassword = (_config["SmtpSettings:AppPassword"] ?? "").Replace(" ", "").Trim();

            if (string.IsNullOrWhiteSpace(senderEmail) || string.IsNullOrWhiteSpace(appPassword))
            {
                return (false, "Chưa cấu hình SenderEmail hoặc AppPassword (hoặc BrevoApiKey / WebhookUrl) của CafeServer.");
            }

            if (appPassword.Length != 16)
            {
                return (false, $"AppPassword của Gmail phải đúng 16 ký tự (hiện tại là {appPassword.Length} ký tự).");
            }

            var message = BuildOtpMessage(senderName, senderEmail, toEmail.Trim(), subject, html, text);

            try
            {
                await SendWithMailKitAsync(message, host, port, senderEmail, appPassword);
                Console.WriteLine($"[SMTP OK] Da gui email OTP ({loaiOtp}) thanh cong toi: {toEmail}");
                return (true, $"Đã gửi mã xác thực OTP tới email {toEmail}. Vui lòng kiểm tra hộp thư đến (hoặc mục Thư rác/Spam).");
            }
            catch (MailKit.Security.AuthenticationException ex)
            {
                Console.WriteLine($"[SMTP AUTH ERROR] {ex.Message}");
                return (false, "Xác thực Gmail thất bại (535): Sai SenderEmail hoặc AppPassword 16 ký tự.");
            }
            catch (SmtpCommandException ex)
            {
                Console.WriteLine($"[SMTP CMD ERROR] Status={ex.StatusCode} | {ex.Message}");
                return (false, $"Máy chủ Gmail từ chối gửi thư ({ex.StatusCode}): {ex.Message}");
            }
            catch (Exception ex) when (ex is SocketException || ex is TimeoutException || ex is SslHandshakeException)
            {
                if (port == 587)
                {
                    try
                    {
                        Console.WriteLine($"[SMTP RETRY] Cong 587 bi chan, dang thu du phong cong 465 (SSL)...");
                        await SendWithMailKitAsync(message, host, 465, senderEmail, appPassword);
                        Console.WriteLine($"[SMTP OK - PORT 465] Da gui email OTP ({loaiOtp}) thanh cong toi: {toEmail}");
                        return (true, $"Đã gửi mã xác thực OTP tới email {toEmail}. Vui lòng kiểm tra hộp thư đến.");
                    }
                    catch (Exception retryEx)
                    {
                        Console.WriteLine($"[SMTP RETRY FAILED] {retryEx.Message}");
                        return (false, $"Cloud đang chặn cổng SMTP (587/465): {retryEx.Message}. Hãy cấu hình SmtpSettings__BrevoApiKey hoặc SmtpSettings__WebhookUrl (HTTPS 443).");
                    }
                }

                Console.WriteLine($"[SMTP NETWORK ERROR] {ex.Message}");
                return (false, $"Lỗi kết nối mạng tới SMTP Server ({host}:{port}): {ex.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SMTP ERROR] {ex}");
                return (false, $"Lỗi gửi email SMTP: {ex.Message}");
            }
        }

        private static async Task<(bool Success, string Message)> SendViaBrevoApiAsync(
            string apiKey,
            string senderName,
            string senderEmail,
            string toEmail,
            string subject,
            string html,
            string text,
            string loaiOtp)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
                req.Headers.Add("api-key", apiKey);
                req.Headers.Add("accept", "application/json");
                req.Content = JsonContent.Create(new
                {
                    sender = new { name = senderName, email = senderEmail },
                    to = new[] { new { email = toEmail } },
                    subject,
                    htmlContent = html,
                    textContent = text
                });

                using var resp = await _http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();

                if (resp.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[BREVO HTTPS OK] Da gui email OTP ({loaiOtp}) thanh cong toi: {toEmail}");
                    return (true, $"Đã gửi mã xác thực OTP tới email {toEmail}. Vui lòng kiểm tra hộp thư đến (hoặc mục Thư rác/Spam).");
                }

                Console.WriteLine($"[BREVO HTTPS ERROR] HTTP {(int)resp.StatusCode}: {body}");
                return (false, $"Gửi email qua Brevo API thất bại (HTTP {(int)resp.StatusCode}): {ExtractErrorDetail(body)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BREVO HTTPS EXCEPTION] {ex.Message}");
                return (false, $"Lỗi kết nối Brevo HTTPS API: {ex.Message}");
            }
        }

        private static async Task<(bool Success, string Message)> SendViaWebhookAsync(
            string webhookUrl,
            string webhookSecret,
            string senderName,
            string toEmail,
            string subject,
            string html,
            string text,
            string loaiOtp)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, webhookUrl);
                req.Content = JsonContent.Create(new
                {
                    secret = webhookSecret,
                    senderName,
                    to = toEmail,
                    subject,
                    html,
                    text
                });

                using var resp = await _http.SendAsync(req);
                string body = await resp.Content.ReadAsStringAsync();

                if (!resp.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[MAIL WEBHOOK ERROR] HTTP {(int)resp.StatusCode}: {body}");
                    return (false, $"Gửi email qua HTTPS Bridge thất bại (HTTP {(int)resp.StatusCode}).");
                }

                // Kiểm tra phản hồi JSON từ Google Apps Script (nếu có trường ok: false)
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("ok", out var okProp) && !okProp.GetBoolean())
                    {
                        string err = doc.RootElement.TryGetProperty("error", out var errProp)
                            ? (errProp.GetString() ?? "Lỗi không xác định")
                            : "Từ chối gửi thư";
                        Console.WriteLine($"[MAIL WEBHOOK REJECTED] {err}");
                        return (false, $"HTTPS Mail Bridge báo lỗi: {err}");
                    }
                }
                catch { }

                Console.WriteLine($"[MAIL WEBHOOK OK] Da gui email OTP ({loaiOtp}) thanh cong toi: {toEmail}");
                return (true, $"Đã gửi mã xác thực OTP tới email {toEmail}. Vui lòng kiểm tra hộp thư đến (hoặc mục Thư rác/Spam).");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MAIL WEBHOOK EXCEPTION] {ex.Message}");
                return (false, $"Lỗi kết nối HTTPS Mail Bridge: {ex.Message}");
            }
        }

        private static string ExtractErrorDetail(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Không có chi tiết";
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("message", out var m))
                    return m.GetString() ?? raw;
            }
            catch { }
            return raw.Length > 180 ? raw[..180] + "..." : raw;
        }

        private static async Task SendWithMailKitAsync(MimeMessage message, string host, int port, string senderEmail, string appPassword)
        {
            using var client = new SmtpClient();
            client.Timeout = 15000;

            var socketOption = port == 465
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;

            await client.ConnectAsync(host, port, socketOption);
            await client.AuthenticateAsync(senderEmail, appPassword);
            await client.SendAsync(message);
            await client.DisconnectAsync(true);
        }

        private static (string Subject, string Html, string Text) BuildOtpContent(string senderName, string otp, string loaiOtp)
        {
            bool isRegister = loaiOtp == "DangKy";
            string title = isRegister ? "Xác thực đăng ký tài khoản" : "Khôi phục mật khẩu";
            string subject = $"[{senderName}] Mã OTP {title.ToLower()}: {otp}";

            string html = $@"
<!DOCTYPE html>
<html>
<body style='margin:0;padding:24px;background-color:#F9F6F1;font-family:Segoe UI,Arial,sans-serif;color:#2C211B;'>
  <div style='max-width:520px;margin:0 auto;background:#FFFFFF;border-radius:14px;overflow:hidden;border:1px solid #E0D6CC;'>
    <div style='background:#281A14;padding:22px 28px;color:#FFFFFF;'>
      <div style='font-size:18px;font-weight:bold;letter-spacing:0.5px;'>{senderName.ToUpper()}</div>
      <div style='font-size:13px;color:#CC8A56;margin-top:4px;'>{title}</div>
    </div>
    <div style='padding:28px;'>
      <p style='margin:0 0 14px;font-size:14px;'>Xin chào,</p>
      <p style='margin:0 0 20px;font-size:14px;line-height:1.5;'>
        Hệ thống vừa nhận được yêu cầu <strong>{title.ToLower()}</strong> bằng địa chỉ email này. Vui lòng nhập mã xác thực bên dưới vào ứng dụng:
      </p>
      <div style='background:#F9F6F1;border:2px dashed #CC8A56;border-radius:10px;padding:18px;text-align:center;margin:20px 0;'>
        <span style='font-size:32px;font-weight:bold;letter-spacing:10px;color:#281A14;'>{otp}</span>
      </div>
      <p style='margin:0 0 8px;font-size:13px;color:#786A62;'>
        • Mã OTP có hiệu lực trong vòng <strong>2 phút</strong>.<br/>
        • Vui lòng không chia sẻ mã này cho bất kỳ ai.
      </p>
    </div>
    <div style='background:#FAF9F7;padding:14px 28px;font-size:12px;color:#786A62;border-top:1px solid #EFEAE4;'>
      Email tự động từ Hệ thống Quản lý Quán Cà Phê — Vui lòng không trả lời thư này.
    </div>
  </div>
</body>
</html>";

            string text = $"Mã OTP {title} của bạn là: {otp}. Mã có hiệu lực trong 2 phút.";
            return (subject, html, text);
        }

        private static MimeMessage BuildOtpMessage(string senderName, string senderEmail, string toEmail, string subject, string html, string text)
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(senderName, senderEmail));
            message.To.Add(MailboxAddress.Parse(toEmail));
            message.Subject = subject;

            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = html,
                TextBody = text
            };

            message.Body = bodyBuilder.ToMessageBody();
            return message;
        }
    }
}
