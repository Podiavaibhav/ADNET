using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Application.Settings;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdPilot.Application.Services;

public sealed class AuthResult
{
    public required LoginResponse Response { get; init; }
    public required string RefreshToken { get; init; }
    public required DateTime RefreshExpiresAt { get; init; }
}

/// <summary>
/// Login, refresh rotation and logout. Access tokens are short lived and only
/// held in browser memory; the refresh token is an opaque value stored hashed
/// and sent back in an HttpOnly cookie.
/// </summary>
public sealed class AuthService(
    IAdPilotDbContext db,
    IPasswordService passwords,
    ITokenService tokens,
    IClock clock,
    IOptions<JwtOptions> jwt)
{
    public async Task<AuthResult> LoginAsync(string email, string password, CancellationToken ct)
    {
        var normalized = Normalize(email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);

        // The service verifies against a dummy hash when the account is missing,
        // so the response time does not reveal whether the email exists.
        var valid = passwords.Verify(user?.PasswordHash, password);
        if (user is null || !valid || !user.IsActive)
        {
            throw AppException.Unauthorized("Email or password is incorrect.");
        }

        return await IssueAsync(user, ct);
    }

    public async Task<AuthResult> RefreshAsync(string rawToken, CancellationToken ct)
    {
        var hash = ITokenService.HashRefreshToken(rawToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || stored.RevokedAt is not null || stored.ExpiresAt <= clock.UtcNow)
        {
            throw AppException.Unauthorized("Refresh token is invalid or expired.");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.IsActive)
        {
            throw AppException.Unauthorized("Account is inactive.");
        }

        var next = await IssueAsync(user, ct);
        stored.RevokedAt = clock.UtcNow;
        stored.ReplacedByHash = ITokenService.HashRefreshToken(next.RefreshToken);
        await db.SaveChangesAsync(ct);
        return next;
    }

    public async Task LogoutAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return;
        }

        var hash = ITokenService.HashRefreshToken(rawToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is { RevokedAt: null })
        {
            stored.RevokedAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserSummary> MeAsync(Guid userId, CancellationToken ct)
    {
        var result = await (
            from u in db.Users.AsNoTracking()
            join t in db.Tenants.AsNoTracking() on u.TenantId equals t.Id
            where u.Id == userId && u.IsActive
            select new UserSummary(
                u.Id, u.Email, u.Role, u.TenantId, t.Name, u.AdvertiserId,
                db.Advertisers.Where(a => a.Id == u.AdvertiserId).Select(a => a.Name).FirstOrDefault()))
            .FirstOrDefaultAsync(ct);

        return result ?? throw AppException.Unauthorized("Account is not available.");
    }

    private async Task<AuthResult> IssueAsync(User user, CancellationToken ct)
    {
        var (access, expiresAt) = tokens.CreateAccessToken(user);
        var refresh = tokens.CreateRefreshToken();
        var refreshExpires = clock.UtcNow.AddDays(jwt.Value.RefreshTokenDays);

        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = ITokenService.HashRefreshToken(refresh),
            CreatedAt = clock.UtcNow,
            ExpiresAt = refreshExpires,
        });
        await db.SaveChangesAsync(ct);

        var summary = await MeAsync(user.Id, ct);
        return new AuthResult
        {
            Response = new LoginResponse(access, (int)Math.Round((expiresAt - clock.UtcNow).TotalSeconds), summary),
            RefreshToken = refresh,
            RefreshExpiresAt = refreshExpires,
        };
    }

    public static string Normalize(string email) => email.Trim().ToLowerInvariant();
}
