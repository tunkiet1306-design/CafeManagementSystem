using CafeServer.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CafeServer.Services
{
    public sealed record FaceChallengePayload(
        int UserId,
        string FullName,
        int RoleId,
        string DeviceMode,
        string ChallengeId,
        string? LivenessChallenge = null);

    public class JwtTokenService
    {
        public const string SchemeName = "CafeJwtBearer";
        private const string PurposeAccess = "access";
        private const string PurposeFaceLogin = "face_login";

        private readonly byte[] _secretBytes;
        private readonly string _issuer;
        private readonly string _audience;
        private readonly int _expireHours;

        public JwtTokenService(IConfiguration config)
        {
            string configuredKey = (config["JwtSettings:SecretKey"] ?? string.Empty).Trim();
            if (configuredKey.Length < 32)
            {
                // Fallback an toàn cho môi trường local nếu chưa đặt biến môi trường JwtSettings__SecretKey
                configuredKey = "TheUITCoffee_Default_Local_JWT_Secret_Key_2026_Change_In_Prod!";
                Console.WriteLine("[SECURITY WARNING] Đang dùng JwtSettings:SecretKey mặc định. Hãy đặt biến môi trường JwtSettings__SecretKey (>= 32 ký tự) khi deploy Production!");
            }

            _secretBytes = Encoding.UTF8.GetBytes(configuredKey);
            _issuer = (config["JwtSettings:Issuer"] ?? "CafeServer").Trim();
            _audience = (config["JwtSettings:Audience"] ?? "CafeClients").Trim();
            int configuredHours = config.GetValue<int?>("JwtSettings:ExpiryHours")
                                  ?? config.GetValue<int?>("JwtSettings:ExpireHours")
                                  ?? 12;
            _expireHours = Math.Clamp(configuredHours, 1, 168);
        }

        public (string Token, DateTime ExpiresAtUtc) GenerateToken(int userId, string fullName, int roleId, string deviceMode)
        {
            DateTime now = DateTime.UtcNow;
            DateTime exp = now.AddHours(_expireHours);

            var headerJson = JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" });
            var payloadJson = JsonSerializer.Serialize(new
            {
                sub = userId.ToString(),
                name = fullName,
                role = roleId.ToString(),
                device = deviceMode,
                purpose = PurposeAccess,
                iss = _issuer,
                aud = _audience,
                iat = new DateTimeOffset(now).ToUnixTimeSeconds(),
                exp = new DateTimeOffset(exp).ToUnixTimeSeconds()
            });

            string headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
            string payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
            string signingInput = $"{headerB64}.{payloadB64}";
            string signatureB64 = ComputeSignature(signingInput);

            return ($"{signingInput}.{signatureB64}", exp);
        }

        /// <summary>
        /// Tạo token thử thách ngắn hạn (5 phút) chỉ dùng cho bước 2 xác thực khuôn mặt đăng nhập.
        /// Token này bị chặn hoàn toàn trên mọi API thông thường và SignalR Hub.
        /// </summary>
        public (string Token, DateTime ExpiresAtUtc) GenerateFaceChallengeToken(
            int userId,
            string fullName,
            int roleId,
            string deviceMode,
            string? livenessChallenge = null)
        {
            DateTime now = DateTime.UtcNow;
            DateTime exp = now.AddMinutes(5);
            string jti = Guid.NewGuid().ToString("N");

            var headerJson = JsonSerializer.Serialize(new { alg = "HS256", typ = "JWT" });
            var payloadJson = JsonSerializer.Serialize(new
            {
                sub = userId.ToString(),
                name = fullName,
                role = roleId.ToString(),
                device = deviceMode,
                purpose = PurposeFaceLogin,
                jti,
                liveness = livenessChallenge ?? string.Empty,
                iss = _issuer,
                aud = _audience,
                iat = new DateTimeOffset(now).ToUnixTimeSeconds(),
                exp = new DateTimeOffset(exp).ToUnixTimeSeconds()
            });

            string headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
            string payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
            string signingInput = $"{headerB64}.{payloadB64}";
            string signatureB64 = ComputeSignature(signingInput);

            return ($"{signingInput}.{signatureB64}", exp);
        }

        public FaceChallengePayload? ValidateFaceChallengeToken(string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;

            string[] parts = token.Split('.');
            if (parts.Length != 3) return null;

            string signingInput = $"{parts[0]}.{parts[1]}";
            string expectedSig = ComputeSignature(signingInput);

            byte[] a = Encoding.ASCII.GetBytes(expectedSig);
            byte[] b = Encoding.ASCII.GetBytes(parts[2]);
            if (a.Length != b.Length || !CryptographicOperations.FixedTimeEquals(a, b))
                return null;

            try
            {
                byte[] payloadBytes = Base64UrlDecode(parts[1]);
                using var doc = JsonDocument.Parse(payloadBytes);
                var root = doc.RootElement;

                if (!root.TryGetProperty("exp", out var expEl) || !expEl.TryGetInt64(out long expUnix))
                    return null;
                if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix)
                    return null;

                if (root.TryGetProperty("iss", out var issEl) && issEl.GetString() != _issuer)
                    return null;

                string purpose = root.TryGetProperty("purpose", out var pEl) ? (pEl.GetString() ?? "") : "";
                if (!string.Equals(purpose, PurposeFaceLogin, StringComparison.Ordinal))
                    return null;

                string sub = root.TryGetProperty("sub", out var subEl) ? (subEl.GetString() ?? "") : "";
                string name = root.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? "") : "";
                string role = root.TryGetProperty("role", out var roleEl) ? (roleEl.GetString() ?? "") : "";
                string device = root.TryGetProperty("device", out var devEl) ? (devEl.GetString() ?? "") : "";
                string jti = root.TryGetProperty("jti", out var jtiEl) ? (jtiEl.GetString() ?? "") : "";
                string? liveness = root.TryGetProperty("liveness", out var livEl) && !string.IsNullOrWhiteSpace(livEl.GetString())
                    ? livEl.GetString()
                    : null;

                if (!int.TryParse(sub, out int userId) || userId <= 0 || !int.TryParse(role, out int roleId))
                    return null;

                return new FaceChallengePayload(userId, name, roleId, device, string.IsNullOrEmpty(jti) ? sub : jti, liveness);
            }
            catch
            {
                return null;
            }
        }

        public ClaimsPrincipal? ValidateToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;

            string[] parts = token.Split('.');
            if (parts.Length != 3) return null;

            string signingInput = $"{parts[0]}.{parts[1]}";
            string expectedSig = ComputeSignature(signingInput);

            byte[] a = Encoding.ASCII.GetBytes(expectedSig);
            byte[] b = Encoding.ASCII.GetBytes(parts[2]);
            if (a.Length != b.Length || !CryptographicOperations.FixedTimeEquals(a, b))
                return null;

            try
            {
                byte[] payloadBytes = Base64UrlDecode(parts[1]);
                using var doc = JsonDocument.Parse(payloadBytes);
                var root = doc.RootElement;

                if (root.TryGetProperty("exp", out var expEl) && expEl.TryGetInt64(out long expUnix))
                {
                    if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix)
                        return null;
                }
                else
                {
                    return null;
                }

                if (root.TryGetProperty("iss", out var issEl) && issEl.GetString() != _issuer)
                    return null;

                // Chặn tuyệt đối việc dùng FaceChallengeToken để gọi các API đã xác thực
                if (root.TryGetProperty("purpose", out var purposeEl))
                {
                    string purpose = purposeEl.GetString() ?? string.Empty;
                    if (!string.Equals(purpose, PurposeAccess, StringComparison.Ordinal))
                        return null;
                }

                string sub = root.TryGetProperty("sub", out var subEl) ? (subEl.GetString() ?? "") : "";
                string name = root.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? "") : "";
                string role = root.TryGetProperty("role", out var roleEl) ? (roleEl.GetString() ?? "") : "";
                string device = root.TryGetProperty("device", out var devEl) ? (devEl.GetString() ?? "") : "";

                if (string.IsNullOrEmpty(sub) || string.IsNullOrEmpty(role))
                    return null;

                var claims = new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, sub),
                    new Claim(ClaimTypes.Name, name),
                    new Claim(ClaimTypes.Role, role),
                    new Claim("device", device)
                };

                var identity = new ClaimsIdentity(claims, SchemeName);
                return new ClaimsPrincipal(identity);
            }
            catch
            {
                return null;
            }
        }

        private string ComputeSignature(string input)
        {
            using var hmac = new HMACSHA256(_secretBytes);
            byte[] hash = hmac.ComputeHash(Encoding.ASCII.GetBytes(input));
            return Base64UrlEncode(hash);
        }

        private static string Base64UrlEncode(byte[] bytes)
            => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] Base64UrlDecode(string input)
        {
            string s = input.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            return Convert.FromBase64String(s);
        }
    }

    public sealed class CafeJwtAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        private readonly JwtTokenService _jwt;

        public CafeJwtAuthenticationHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            JwtTokenService jwt)
            : base(options, logger, encoder)
        {
            _jwt = jwt;
        }

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? token = null;

            string authHeader = Request.Headers.Authorization.ToString();
            if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = authHeader["Bearer ".Length..].Trim();
            }
            else if (Request.Path.StartsWithSegments("/cafehub") && Request.Query.TryGetValue("access_token", out var qToken))
            {
                // SignalR WebSocket truyền access_token qua query string
                token = qToken.ToString().Trim();
            }

            if (string.IsNullOrWhiteSpace(token))
                return AuthenticateResult.NoResult();

            var principal = _jwt.ValidateToken(token);
            if (principal == null)
                return AuthenticateResult.Fail("Token không hợp lệ hoặc đã hết hạn.");

            int? userId = CallerClaimsHelper.GetUserId(principal);
            int roleId = CallerClaimsHelper.GetRoleId(principal);
            if (userId.HasValue && roleId is 1 or 2 or 3)
            {
                var db = Context.RequestServices.GetService<CafeDbContext>();
                if (db != null)
                {
                    var staffState = await db.NhanViens
                        .AsNoTracking()
                        .Where(n => n.MaNV == userId.Value)
                        .Select(n => new { n.TrangThai, n.RoleID })
                        .FirstOrDefaultAsync();

                    if (staffState == null || !staffState.TrangThai || staffState.RoleID != roleId)
                        return AuthenticateResult.Fail("Tài khoản nhân viên đã bị khóa hoặc thay đổi quyền. Vui lòng đăng nhập lại.");
                }
            }

            var ticket = new AuthenticationTicket(principal, JwtTokenService.SchemeName);
            return AuthenticateResult.Success(ticket);
        }

        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.ContentType = "application/json; charset=utf-8";
            await Response.WriteAsync(JsonSerializer.Serialize(new
            {
                success = false,
                message = "Phiên đăng nhập không hợp lệ hoặc đã hết hạn. Vui lòng đăng nhập lại!"
            }));
        }

        protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            Response.ContentType = "application/json; charset=utf-8";
            await Response.WriteAsync(JsonSerializer.Serialize(new
            {
                success = false,
                message = "Tài khoản của bạn không có quyền thực hiện chức năng này!"
            }));
        }
    }
}
