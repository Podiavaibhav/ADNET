using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

public sealed class CampaignService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock,
    AuditWriter audit)
{
    private static readonly string[] SortFields =
        ["name", "channel", "status", "startDate", "endDate", "budget", "spent", "createdAt"];

    public async Task<PagedResult<CampaignDto>> ListAsync(
        int page, int pageSize, string? search, Guid? advertiserId, string? channel,
        string? status, DateOnly? from, DateOnly? to, string? sort, string? direction,
        CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var query = access.Campaigns(db);
        if (advertiserId is { } id)
        {
            query = query.Where(c => c.AdvertiserId == id);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.Name.Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(channel) && EnumText.TryParseChannel(channel, out var parsedChannel))
        {
            query = query.Where(c => c.Channel == parsedChannel);
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<CampaignStatus>(status, true, out var parsedStatus))
        {
            query = query.Where(c => c.Status == parsedStatus);
        }

        if (from is { } f)
        {
            query = query.Where(c => c.EndDate >= f);
        }

        if (to is { } t)
        {
            query = query.Where(c => c.StartDate <= t);
        }

        var field = sort is not null && SortFields.Contains(sort, StringComparer.OrdinalIgnoreCase)
            ? sort.ToLowerInvariant()
            : "createdAt";
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase) || sort is null;

        IOrderedQueryable<Campaign> ordered = field switch
        {
            "name" => descending ? query.OrderByDescending(c => c.Name) : query.OrderBy(c => c.Name),
            "channel" => descending ? query.OrderByDescending(c => c.Channel) : query.OrderBy(c => c.Channel),
            "status" => descending ? query.OrderByDescending(c => c.Status) : query.OrderBy(c => c.Status),
            "startdate" => descending ? query.OrderByDescending(c => c.StartDate) : query.OrderBy(c => c.StartDate),
            "enddate" => descending ? query.OrderByDescending(c => c.EndDate) : query.OrderBy(c => c.EndDate),
            "budget" => descending ? query.OrderByDescending(c => c.Budget) : query.OrderBy(c => c.Budget),
            "spent" => descending ? query.OrderByDescending(c => c.Spent) : query.OrderBy(c => c.Spent),
            _ => descending ? query.OrderByDescending(c => c.CreatedAt) : query.OrderBy(c => c.CreatedAt),
        };

        var total = await ordered.CountAsync(ct);
        var rows = await ordered.ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var names = await AdvertiserNamesAsync(rows.Select(r => r.AdvertiserId), ct);
        return new PagedResult<CampaignDto>(
            rows.Select(c => ToDto(c, names.GetValueOrDefault(c.AdvertiserId, string.Empty))).ToList(),
            page, pageSize, total);
    }

    public async Task<CampaignDetailDto> GetAsync(Guid id, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        var campaign = await access.RequireCampaignAsync(db, id, ct);
        var advertiserName = await db.Advertisers.AsNoTracking()
            .Where(a => a.Id == campaign.AdvertiserId).Select(a => a.Name).FirstOrDefaultAsync(ct) ?? string.Empty;

        var spendQuery = db.SpendEntries.AsNoTracking()
            .Where(s => s.TenantId == access.TenantId && s.CampaignId == id);
        var spendCount = await spendQuery.CountAsync(ct);
        var spend = await spendQuery.OrderByDescending(s => s.OccurredAt)
            .Take(20)
            .Select(s => new SpendEntryDto(s.Id, s.Amount, s.OccurredAt, s.IdempotencyKey))
            .ToListAsync(ct);

        var since = DateOnly.FromDateTime(clock.UtcNow).AddDays(-29);
        var delivery = await db.DailyCampaignStats.AsNoTracking()
            .Where(s => s.TenantId == access.TenantId && s.CampaignId == id && s.Date >= since)
            .OrderBy(s => s.Date)
            .Select(s => new DeliveryPoint(s.Date, s.Impressions, s.Clicks))
            .ToListAsync(ct);

        return new CampaignDetailDto(ToDto(campaign, advertiserName), spend, delivery.ToArray(), spendCount);
    }

    public async Task<CampaignDto> CreateAsync(CampaignRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();
        var advertiser = await access.RequireAdvertiserAsync(db, request.AdvertiserId, ct);
        if (!advertiser.IsActive)
        {
            throw AppException.Conflict("Campaigns cannot be created for an inactive advertiser.");
        }

        var (name, channel) = Validate(request, 0);

        var campaign = new Campaign
        {
            Id = Guid.NewGuid(),
            TenantId = access.TenantId,
            AdvertiserId = advertiser.Id,
            Name = name,
            Channel = channel,
            Status = CampaignStatus.Draft,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            Budget = decimal.Round(request.Budget, 2),
            Spent = 0,
            CreatedAt = clock.UtcNow,
        };
        db.Campaigns.Add(campaign);
        audit.Add("campaign.created", "Campaign", campaign.Id.ToString(), null, Snapshot(campaign));
        await db.SaveChangesAsync(ct);
        return ToDto(campaign, advertiser.Name);
    }

    public async Task<CampaignDto> UpdateAsync(Guid id, CampaignRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();
        var campaign = await access.RequireCampaignAsync(db, id, ct, tracking: true);

        if (!CampaignRules.IsEditable(campaign.Status))
        {
            throw AppException.Conflict("Completed campaigns are read-only.");
        }

        RequireRowVersion(campaign, request.RowVersion);
        var (name, channel) = Validate(request, campaign.Spent);

        if (request.AdvertiserId != campaign.AdvertiserId)
        {
            var advertiser = await access.RequireAdvertiserAsync(db, request.AdvertiserId, ct);
            if (!advertiser.IsActive)
            {
                throw AppException.Conflict("Campaigns cannot be moved to an inactive advertiser.");
            }

            campaign.AdvertiserId = advertiser.Id;
        }

        var before = Snapshot(campaign);
        campaign.Name = name;
        campaign.Channel = channel;
        campaign.StartDate = request.StartDate;
        campaign.EndDate = request.EndDate;
        campaign.Budget = decimal.Round(request.Budget, 2);
        audit.Add("campaign.updated", "Campaign", campaign.Id.ToString(), before, Snapshot(campaign));
        await SaveWithConflictAsync(ct);

        var advertiserName = await db.Advertisers.AsNoTracking()
            .Where(a => a.Id == campaign.AdvertiserId).Select(a => a.Name).FirstOrDefaultAsync(ct) ?? string.Empty;
        return ToDto(campaign, advertiserName);
    }

    public async Task<CampaignDto> ChangeStatusAsync(
        Guid id, CampaignStatusRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();
        var campaign = await access.RequireCampaignAsync(db, id, ct, tracking: true);

        if (!Enum.TryParse<CampaignStatus>(request.Status, true, out var next))
        {
            throw AppException.Validation("Unknown campaign status.", "status");
        }

        if (campaign.Status == next)
        {
            throw AppException.Conflict($"Campaign is already {next}.");
        }

        if (!CampaignRules.CanTransition(campaign.Status, next))
        {
            throw AppException.Conflict(
                $"A {campaign.Status} campaign cannot move to {next}.",
                "Invalid status transition");
        }

        RequireRowVersion(campaign, request.RowVersion);
        var before = new { campaign.Status };
        campaign.Status = next;
        audit.Add("campaign.status", "Campaign", campaign.Id.ToString(), before, new { campaign.Status });
        await SaveWithConflictAsync(ct);

        var advertiserName = await db.Advertisers.AsNoTracking()
            .Where(a => a.Id == campaign.AdvertiserId).Select(a => a.Name).FirstOrDefaultAsync(ct) ?? string.Empty;
        return ToDto(campaign, advertiserName);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();
        var campaign = await access.RequireCampaignAsync(db, id, ct, tracking: true);

        var hasEvents = await db.AdEvents.AnyAsync(e => e.TenantId == access.TenantId && e.CampaignId == id, ct);
        var hasSpend = campaign.Spent > 0
                       || await db.SpendEntries.AnyAsync(s => s.TenantId == access.TenantId && s.CampaignId == id, ct);

        if (!CampaignRules.CanDelete(campaign.Status, hasEvents || hasSpend))
        {
            throw AppException.Conflict("Only a draft with no events or spend can be deleted.");
        }

        var hasStats = await db.DailyCampaignStats.AnyAsync(
            s => s.TenantId == access.TenantId && s.CampaignId == id, ct);
        if (hasStats)
        {
            throw AppException.Conflict("Campaign has recorded delivery and cannot be deleted.");
        }

        db.Campaigns.Remove(campaign);
        audit.Add("campaign.deleted", "Campaign", id.ToString(), Snapshot(campaign), null);
        await SaveWithConflictAsync(ct);
    }

    private (string Name, Channel Channel) Validate(CampaignRequest request, decimal spent)
    {
        var nameError = CampaignRules.ValidateName(request.Name);
        if (nameError is not null)
        {
            throw AppException.Validation(nameError, "name");
        }

        if (!EnumText.TryParseChannel(request.Channel, out var channel))
        {
            throw AppException.Validation("Channel must be Search, Social, Display or Video.", "channel");
        }

        var dateError = CampaignRules.ValidateDates(request.StartDate, request.EndDate);
        if (dateError is not null)
        {
            throw AppException.Validation(dateError, "endDate");
        }

        if (decimal.Round(request.Budget, 2) != request.Budget)
        {
            throw AppException.Validation("Budget allows at most two decimals.", "budget");
        }

        var budgetError = CampaignRules.ValidateBudget(request.Budget, spent);
        if (budgetError is not null)
        {
            throw AppException.Validation(budgetError, "budget");
        }

        return (request.Name.Trim(), channel);
    }

    private static void RequireRowVersion(Campaign campaign, string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            throw AppException.Validation("rowVersion is required for edits.", "rowVersion");
        }

        try
        {
            Convert.FromBase64String(rowVersion);
        }
        catch (FormatException)
        {
            throw AppException.Validation("rowVersion must be base64.", "rowVersion");
        }
    }

    private async Task SaveWithConflictAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict(
                "This campaign was changed by someone else. Reload it and try again.",
                "Stale campaign");
        }
    }

    private static object Snapshot(Campaign c) => new
    {
        c.Name,
        Channel = c.Channel.ToString(),
        Status = c.Status.ToString(),
        StartDate = c.StartDate.ToString("yyyy-MM-dd"),
        EndDate = c.EndDate.ToString("yyyy-MM-dd"),
        c.Budget,
        c.Spent,
        c.AdvertiserId,
    };

    private async Task<Dictionary<Guid, string>> AdvertiserNamesAsync(
        IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Advertisers.AsNoTracking()
            .Where(a => list.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);
    }

    public static CampaignDto ToDto(Campaign c, string advertiserName) => new(
        c.Id,
        c.AdvertiserId,
        advertiserName,
        c.Name,
        c.Channel.ToApi(),
        c.Status.ToApi(),
        c.StartDate,
        c.EndDate,
        c.Budget,
        c.Spent,
        c.Remaining,
        c.BudgetUsedPercent,
        Convert.ToBase64String(c.RowVersion ?? []),
        c.CreatedAt,
        CampaignRules.NextStatuses(c.Status).Select(s => s.ToApi()).ToList());
}
