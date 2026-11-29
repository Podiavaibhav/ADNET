using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace AdPilot.Application.Abstractions;

/// <summary>
/// The persistence surface the use cases need. The interface lives in
/// Application so use cases never depend on the EF implementation, while the
/// API still wires a single <see cref="DbContext"/> per request.
/// </summary>
public interface IAdPilotDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<User> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<ApiKey> ApiKeys { get; }
    DbSet<Advertiser> Advertisers { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<SpendEntry> SpendEntries { get; }
    DbSet<AdEvent> AdEvents { get; }
    DbSet<DailyCampaignStat> DailyCampaignStats { get; }
    DbSet<AttributionCredit> AttributionCredits { get; }
    DbSet<AttributionRun> AttributionRuns { get; }
    DbSet<FailedEvent> FailedEvents { get; }
    DbSet<AuditLog> AuditLogs { get; }

    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The verified identity of the current request. Tenant, role and advertiser
/// scope are set by authentication middleware only, never by request data.
/// </summary>
public interface ITenantScope
{
    Guid? TenantId { get; }
    Guid? UserId { get; }
    Guid? AdvertiserId { get; }
    string? Role { get; }
    bool IsAuthenticated { get; }

    /// <summary>Used by middleware, the setup tool and integration tests.</summary>
    void Set(Guid? tenantId, Guid? userId = null, string? role = null, Guid? advertiserId = null);
}

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public interface IPasswordService
{
    string Hash(string password);

    /// <summary>
    /// Verifies a stored hash. A null hash still runs a dummy verification and
    /// returns false, so a missing account and a wrong password cost the same.
    /// </summary>
    bool Verify(string? hash, string password);
}

public interface ITokenService
{
    /// <summary>Short-lived access token. Only the API verifies it.</summary>
    (string Token, DateTime ExpiresAt) CreateAccessToken(User user);

    /// <summary>Opaque refresh token. Only its hash is stored.</summary>
    string CreateRefreshToken();

    static string HashRefreshToken(string token) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(token)));
}

public interface IAssistantProvider
{
    string Mode { get; }
}
