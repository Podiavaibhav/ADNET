using AdPilot.Application.Abstractions;
using AdPilot.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AdPilot.Api.Middleware;

/// <summary>
/// Step 1 of the authenticated request flow: a token is not enough; the account
/// must still exist and be active. The database is the authority for role and
/// advertiser scope, so a deactivated user loses access before the token expires.
/// </summary>
public sealed class ActiveUserMiddleware(RequestDelegate next, IMemoryCache cache)
{
    /// <summary>
    /// How long one account lookup is reused. This runs in front of every
    /// request, so a short window removes a round trip from each one; the price
    /// is that a deactivation takes up to this long to take effect.
    /// </summary>
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    public async Task InvokeAsync(HttpContext context, IAdPilotDbContext db, ITenantScope scope)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userId = context.User.UserId();
            if (userId is null)
            {
                await RejectAsync(context);
                return;
            }

            var account = await cache.GetOrCreateAsync(
                $"active-user:{userId}",
                entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = CacheFor;
                    return LookupAsync(db, userId.Value);
                });

            if (account is null || !account.IsActive)
            {
                await RejectAsync(context);
                return;
            }

            scope.Set(account.TenantId, account.Id, account.Role, account.AdvertiserId);
        }

        await next(context);
    }

    private static async Task<Account?> LookupAsync(IAdPilotDbContext db, Guid userId)
        => await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new Account(u.Id, u.TenantId, u.Role, u.AdvertiserId, u.IsActive))
            .FirstOrDefaultAsync();

    private sealed record Account(
        Guid Id, Guid TenantId, string Role, Guid? AdvertiserId, bool IsActive);

    private static async Task RejectAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new
        {
            type = "https://tools.ietf.org/html/rfc9110#section-15.5.2",
            title = "Unauthorized",
            status = 401,
            detail = "The account is inactive or no longer exists.",
            traceId = CorrelationIdMiddleware.Get(context),
        });
    }
}
