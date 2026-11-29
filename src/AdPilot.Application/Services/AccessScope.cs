using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

/// <summary>
/// The single place that turns a verified identity into a query scope. Every
/// read goes through it, so a forgotten viewer filter is a compile error rather
/// than a silent data leak. RLS repeats the tenant check in the database.
/// </summary>
public sealed class AccessScope
{
    private readonly ITenantScope _scope;

    private AccessScope(ITenantScope scope) => _scope = scope;

    public static AccessScope From(ITenantScope scope)
    {
        if (scope.TenantId is null)
        {
            throw AppException.Unauthorized();
        }

        if (scope.Role == Roles.AdvertiserViewer && scope.AdvertiserId is null)
        {
            throw AppException.Forbidden("A viewer account is not linked to an advertiser.");
        }

        return new AccessScope(scope);
    }

    public Guid TenantId => _scope.TenantId!.Value;
    public Guid UserId => _scope.UserId ?? Guid.Empty;
    public string Role => _scope.Role ?? string.Empty;
    public Guid? ViewerAdvertiserId =>
        Role == Roles.AdvertiserViewer ? _scope.AdvertiserId : null;

    public bool IsAdmin => Role == Roles.AgencyAdmin;
    public bool CanWriteCampaigns => AdPilot.Domain.Roles.CanWriteCampaigns(Role);
    public bool CanViewAudit => IsAdmin;

    public void RequireWriteCampaigns()
    {
        if (!CanWriteCampaigns)
        {
            throw AppException.Forbidden("Campaign changes require a manager or admin role.");
        }
    }

    public void RequireAdmin(string action = "This action")
    {
        if (!IsAdmin)
        {
            throw AppException.Forbidden($"{action} requires the agency admin role.");
        }
    }

    /// <summary>Viewers see one advertiser; everybody else sees the tenant.</summary>
    public IQueryable<Advertiser> Advertisers(IAdPilotDbContext db)
    {
        var query = db.Advertisers.AsNoTracking().Where(a => a.TenantId == TenantId);
        return ViewerAdvertiserId is { } advertiserId
            ? query.Where(a => a.Id == advertiserId)
            : query;
    }

    public IQueryable<Campaign> Campaigns(IAdPilotDbContext db)
    {
        var query = db.Campaigns.AsNoTracking().Where(c => c.TenantId == TenantId);
        return ViewerAdvertiserId is { } advertiserId
            ? query.Where(c => c.AdvertiserId == advertiserId)
            : query;
    }

    /// <summary>Resolves an advertiser id from a request body inside the user's scope.</summary>
    public async Task<Advertiser> RequireAdvertiserAsync(
        IAdPilotDbContext db, Guid advertiserId, CancellationToken ct)
    {
        var advertiser = await db.Advertisers
            .FirstOrDefaultAsync(a => a.TenantId == TenantId && a.Id == advertiserId, ct)
            ?? throw AppException.NotFound("Advertiser");

        if (ViewerAdvertiserId is { } own && own != advertiserId)
        {
            // 404, not 403: the record is outside this viewer's scope.
            throw AppException.NotFound("Advertiser");
        }

        return advertiser;
    }

    public async Task<Campaign> RequireCampaignAsync(
        IAdPilotDbContext db, Guid campaignId, CancellationToken ct, bool tracking = false)
    {
        var query = tracking ? db.Campaigns : db.Campaigns.AsNoTracking();
        var campaign = await query
            .FirstOrDefaultAsync(c => c.TenantId == TenantId && c.Id == campaignId, ct)
            ?? throw AppException.NotFound("Campaign");

        if (ViewerAdvertiserId is { } own && own != campaign.AdvertiserId)
        {
            throw AppException.NotFound("Campaign");
        }

        return campaign;
    }
}
