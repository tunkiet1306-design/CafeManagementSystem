using System.Security.Cryptography;
using System.Text;

namespace CafeServer.Services
{
    public static class PasswordHelper
    {
        private const string Pbkdf2Prefix = "PBKDF2$";
        private const int DefaultIterations = 100_000;
        private const int SaltSize = 16;
        private const int HashSize = 32;

        /// <summary>
        /// Tạo mật khẩu băm PBKDF2-HMAC-SHA256 kèm salt ngẫu nhiên 128-bit.
        /// Định dạng: PBKDF2$&lt;iterations&gt;$&lt;saltBase64&gt;$&lt;hashBase64&gt;
        /// </summary>
        public static string HashPassword(string rawPassword)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(rawPassword),
                salt,
                DefaultIterations,
                HashAlgorithmName.SHA256,
                HashSize);

            return $"{Pbkdf2Prefix}{DefaultIterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        /// <summary>
        /// Xác thực mật khẩu hỗ trợ cả PBKDF2 mới lẫn SHA-256 cũ (không muối) để tự động nâng cấp dần trong DB.
        /// </summary>
        public static bool VerifyPassword(string rawPassword, string? storedHash, out bool needsRehash)
        {
            needsRehash = false;
            if (string.IsNullOrEmpty(rawPassword) || string.IsNullOrWhiteSpace(storedHash))
                return false;

            string trimmed = storedHash.Trim();
            if (trimmed.StartsWith(Pbkdf2Prefix, StringComparison.Ordinal))
            {
                string[] parts = trimmed.Split('$');
                if (parts.Length != 4)
                    return false;

                if (!int.TryParse(parts[1], out int iterations) || iterations < 10_000)
                    return false;

                try
                {
                    byte[] salt = Convert.FromBase64String(parts[2]);
                    byte[] expected = Convert.FromBase64String(parts[3]);
                    byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                        Encoding.UTF8.GetBytes(rawPassword),
                        salt,
                        iterations,
                        HashAlgorithmName.SHA256,
                        expected.Length);

                    bool matched = CryptographicOperations.FixedTimeEquals(actual, expected);
                    if (matched && iterations < DefaultIterations)
                        needsRehash = true;
                    return matched;
                }
                catch (FormatException)
                {
                    return false;
                }
            }

            // Tương thích ngược với hash SHA-256 64 ký tự hex cũ
            string legacyHash = HashSha256(rawPassword);
            byte[] legacyBytes = Encoding.ASCII.GetBytes(legacyHash);
            byte[] storedBytes = Encoding.ASCII.GetBytes(trimmed.ToLowerInvariant());
            if (legacyBytes.Length == storedBytes.Length && CryptographicOperations.FixedTimeEquals(legacyBytes, storedBytes))
            {
                needsRehash = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Helper tương thích ngược chỉ dùng để verify hash SHA-256 cũ trong DB trước khi migrate sang PBKDF2.
        /// </summary>
        public static string HashSha256(string rawPassword)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawPassword));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}
