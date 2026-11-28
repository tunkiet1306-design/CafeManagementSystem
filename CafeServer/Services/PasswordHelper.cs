using System.Security.Cryptography;
using System.Text;

namespace CafeServer.Services
{
    public class PasswordHelper
    {
        public static string HashSha256(string rawPassword)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawPassword));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}
