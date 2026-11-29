using AdPilot.Application.Abstractions;

namespace AdPilot.Infrastructure.Persistence;

/// <summary>
/// One instance per request (or per worker message). Authentication middleware
/// is the only production writer; the setup tool and tests set it explicitly.
/// </summary>
public sealed class TenantScope : ITenantScope
{
    public Guid? TenantId { get; private set; }
    public Guid? UserId { get; private set; }
    public Guid? AdvertiserId { get; private set; }
    public string? Role { get; private set; }
    public bool IsAuthenticated => UserId is not null || Role is not null;

    public void Set(Guid? tenantId, Guid? userId = null, string? role = null, Guid? advertiserId = null)
    {
        TenantId = tenantId;
        UserId = userId;
        Role = role;
        AdvertiserId = advertiserId;
    }
}
