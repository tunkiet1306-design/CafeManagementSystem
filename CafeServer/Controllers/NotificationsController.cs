using CafeServer.Data;
using CafeServer.Models;
using CafeServer.Services;
using CafeShared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeServer.Controllers
{
    [ApiController]
    [Authorize]
    [Route("api/notifications")]
    public class NotificationsController : ControllerBase
    {
        private readonly CafeDbContext _db;

        public NotificationsController(CafeDbContext db)
        {
            _db = db;
        }

        private (string UserType, int UserId, string[] Scopes)? ResolveCaller()
        {
            int? userId = CallerClaimsHelper.GetUserId(User);
            if (!userId.HasValue || userId.Value <= 0)
                return null;

            if (!CallerClaimsHelper.IsStaff(User))
                return ("Customer", userId.Value, new[] { "Customer" });

            if (User.IsInRole("1"))
                return ("Staff", userId.Value, new[] { "Admin", "QuanLy" });
            if (User.IsInRole("2"))
                return ("Staff", userId.Value, new[] { "QuanLy" });
            if (User.IsInRole("3"))
                return ("Staff", userId.Value, new[] { "KDS" });

            return null;
        }

        private IQueryable<ThongBao> BuildScopedQuery(string userType, int userId, string[] scopes)
        {
            var cutoff = DateTime.Now.AddDays(-30);
            if (userType == "Customer")
            {
                return _db.ThongBaos.AsNoTracking()
                    .Where(t => t.CreatedAt >= cutoff &&
                                t.TargetScope == "Customer" &&
                                t.TargetUserId == userId);
            }

            return _db.ThongBaos.AsNoTracking()
                .Where(t => t.CreatedAt >= cutoff &&
                            scopes.Contains(t.TargetScope) &&
                            (t.TargetUserId == null || t.TargetUserId == userId));
        }

        [HttpGet("history")]
        public async Task<IActionResult> GetHistory([FromQuery] int limit = 80)
        {
            var caller = ResolveCaller();
            if (caller == null)
                return Unauthorized(ApiResponse<List<NotificationHistoryDto>>.Fail("Phiên đăng nhập không hợp lệ."));

            var (userType, userId, scopes) = caller.Value;
            int take = Math.Clamp(limit, 1, 200);

            var state = await _db.ThongBaoTrangThaiUsers
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserType == userType && x.UserId == userId);

            int lastReadId = state?.LastReadId ?? 0;
            int clearedBeforeId = state?.ClearedBeforeId ?? 0;

            var rows = await BuildScopedQuery(userType, userId, scopes)
                .Where(t => t.MaTB > clearedBeforeId)
                .OrderByDescending(t => t.MaTB)
                .Take(take)
                .ToListAsync();

            var rowIds = rows.Where(r => r.MaTB > lastReadId).Select(r => r.MaTB).ToList();
            HashSet<int> readSet = rowIds.Count > 0
                ? (await _db.ThongBaoDaDocs
                    .AsNoTracking()
                    .Where(d => d.UserType == userType && d.UserId == userId && rowIds.Contains(d.MaTB))
                    .Select(d => d.MaTB)
                    .ToListAsync()).ToHashSet()
                : new HashSet<int>();

            var result = rows.Select(r => new NotificationHistoryDto
            {
                MaTB = r.MaTB,
                Title = r.Title,
                Message = r.Message,
                Kind = r.Kind,
                TargetTab = r.TargetTab,
                CreatedAt = r.CreatedAt,
                IsRead = r.MaTB <= lastReadId || readSet.Contains(r.MaTB)
            }).ToList();

            return Ok(ApiResponse<List<NotificationHistoryDto>>.Ok(result));
        }

        [HttpPost("{maTB}/read")]
        public async Task<IActionResult> MarkRead(int maTB)
        {
            var caller = ResolveCaller();
            if (caller == null)
                return Unauthorized(ApiResponse<bool>.Fail("Phiên đăng nhập không hợp lệ."));

            var (userType, userId, _) = caller.Value;
            var state = await _db.ThongBaoTrangThaiUsers
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserType == userType && x.UserId == userId);

            if (state != null && maTB <= state.LastReadId)
                return Ok(ApiResponse<bool>.Ok(true));

            bool exists = await _db.ThongBaoDaDocs.AnyAsync(d => d.UserType == userType && d.UserId == userId && d.MaTB == maTB);
            if (!exists)
            {
                _db.ThongBaoDaDocs.Add(new ThongBaoDaDoc
                {
                    UserType = userType,
                    UserId = userId,
                    MaTB = maTB
                });
                await _db.SaveChangesAsync();
            }

            return Ok(ApiResponse<bool>.Ok(true));
        }

        [HttpPost("read-all")]
        public async Task<IActionResult> MarkAllRead()
        {
            var caller = ResolveCaller();
            if (caller == null)
                return Unauthorized(ApiResponse<bool>.Fail("Phiên đăng nhập không hợp lệ."));

            var (userType, userId, scopes) = caller.Value;
            int maxId = await BuildScopedQuery(userType, userId, scopes).MaxAsync(t => (int?)t.MaTB) ?? 0;

            var state = await _db.ThongBaoTrangThaiUsers.FindAsync(userType, userId);
            if (state == null)
            {
                state = new ThongBaoTrangThaiUser { UserType = userType, UserId = userId, LastReadId = maxId, ClearedBeforeId = 0 };
                _db.ThongBaoTrangThaiUsers.Add(state);
            }
            else if (maxId > state.LastReadId)
            {
                state.LastReadId = maxId;
            }

            var extraReads = await _db.ThongBaoDaDocs
                .Where(d => d.UserType == userType && d.UserId == userId && d.MaTB <= state.LastReadId)
                .ToListAsync();
            if (extraReads.Count > 0)
                _db.ThongBaoDaDocs.RemoveRange(extraReads);

            await _db.SaveChangesAsync();
            return Ok(ApiResponse<bool>.Ok(true));
        }

        [HttpPost("clear")]
        public async Task<IActionResult> ClearAll()
        {
            var caller = ResolveCaller();
            if (caller == null)
                return Unauthorized(ApiResponse<bool>.Fail("Phiên đăng nhập không hợp lệ."));

            var (userType, userId, scopes) = caller.Value;
            int maxId = await BuildScopedQuery(userType, userId, scopes).MaxAsync(t => (int?)t.MaTB) ?? 0;

            var state = await _db.ThongBaoTrangThaiUsers.FindAsync(userType, userId);
            if (state == null)
            {
                state = new ThongBaoTrangThaiUser
                {
                    UserType = userType,
                    UserId = userId,
                    LastReadId = maxId,
                    ClearedBeforeId = maxId
                };
                _db.ThongBaoTrangThaiUsers.Add(state);
            }
            else
            {
                if (maxId > state.LastReadId) state.LastReadId = maxId;
                if (maxId > state.ClearedBeforeId) state.ClearedBeforeId = maxId;
            }

            var extraReads = await _db.ThongBaoDaDocs
                .Where(d => d.UserType == userType && d.UserId == userId)
                .ToListAsync();
            if (extraReads.Count > 0)
                _db.ThongBaoDaDocs.RemoveRange(extraReads);

            await _db.SaveChangesAsync();
            return Ok(ApiResponse<bool>.Ok(true));
        }
    }
}
