using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System.Net.Sockets;

namespace CafeServer.Services
{
    public class EmailService
    {
        private readonly IConfiguration _config;

        public EmailService(IConfiguration config)
        {
            _config = config;
        }

        public async Task<(bool Success, string Message)> SendOtpEmailAsync(string toEmail, string otp, string loaiOtp)
        {
            var host = (_config["SmtpSettings:Host"] ?? "smtp.gmail.com").Trim();
            var port = _config.GetValue<int>("SmtpSettings:Port", 587);
            var senderName = (_config["SmtpSettings:SenderName"] ?? "The UIT Coffee").Trim();
            var senderEmail = (_config["SmtpSettings:SenderEmail"] ?? "").Trim();
            var appPassword = (_config["SmtpSettings:AppPassword"] ?? "").Replace(" ", "").Trim();

            if (string.IsNullOrWhiteSpace(senderEmail) || string.IsNullOrWhiteSpace(appPassword))
            {
                return (false, "Chưa cấu hình SenderEmail hoặc AppPassword trong appsettings.json của CafeServer.");
            }

            if (appPassword.Length != 16)
            {
                return (false, $"AppPassword của Gmail phải đúng 16 ký tự (hiện tại là {appPassword.Length} ký tự).");
            }

            var message = BuildOtpMessage(senderName, senderEmail, toEmail.Trim(), otp, loaiOtp);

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
                        return (false, $"Không kết nối được máy chủ Gmail (cả cổng 587 và 465 đều lỗi): {retryEx.Message}");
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

        private static MimeMessage BuildOtpMessage(string senderName, string senderEmail, string toEmail, string otp, string loaiOtp)
        {
            bool isRegister = loaiOtp == "DangKy";
            string title = isRegister ? "Xác thực đăng ký tài khoản" : "Khôi phục mật khẩu";
            string subject = $"[{senderName}] Mã OTP {title.ToLower()}: {otp}";

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(senderName, senderEmail));
            message.To.Add(MailboxAddress.Parse(toEmail));
            message.Subject = subject;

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

            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = html,
                TextBody = $"Mã OTP {title} của bạn là: {otp}. Mã có hiệu lực trong 2 phút."
            };

            message.Body = bodyBuilder.ToMessageBody();
            return message;
        }
    }
}