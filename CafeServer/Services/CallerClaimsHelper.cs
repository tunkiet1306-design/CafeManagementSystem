using System.Security.Claims;

namespace CafeServer.Services
{
    /// <summary>
    /// Helper đọc thông tin người gọi từ JWT Claims để kiểm tra quyền sở hữu và vai trò.
    /// </summary>
    public static class CallerClaimsHelper
    {
        public static int? GetUserId(ClaimsPrincipal? user)
        {
            var raw = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(raw, out int id) && id > 0 ? id : null;
        }

        public static int GetRoleId(ClaimsPrincipal? user)
        {
            var raw = user?.FindFirstValue(ClaimTypes.Role);
            return int.TryParse(raw, out int role) ? role : -1;
        }

        public static bool IsStaff(ClaimsPrincipal? user)
        {
            int role = GetRoleId(user);
            return role is 1 or 2 or 3;
        }

        public static bool IsManagerOrCashier(ClaimsPrincipal? user)
        {
            int role = GetRoleId(user);
            return role is 1 or 2;
        }
    }
}
