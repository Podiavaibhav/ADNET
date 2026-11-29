using AdPilot.Application.Abstractions;
using AdPilot.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Api.Middleware;

/// <summary>
/// Step 1 of the authenticated request flow: a token is not enough; the account
/// must still exist and be active. The database is the authority for role and
/// advertiser scope, so a deactivated user loses access before the token expires.
/// </summary>
public sealed class ActiveUserMiddleware(RequestDelegate next)
{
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

            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
            if (user is null || !user.IsActive)
            {
                await RejectAsync(context);
                return;
            }

            scope.Set(user.TenantId, user.Id, user.Role, user.AdvertiserId);
        }

        await next(context);
    }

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
