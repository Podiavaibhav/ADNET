using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

/// <summary>
/// Attribution runs: collect the eligible clicks, send the journeys to the
/// Python service, then replace the selected conversions' credits in a single
/// transaction. A failed run keeps the previous results.
/// </summary>
public sealed class AttributionService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock,
    IAttributionClient client)
{
    public const int MaxConversionsPerRun = 10_000;
    private const int BatchSize = 500;
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(10);

    public async Task<AttributionRunDto> RunAsync(AttributionRunRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();
        await access.RequireAdvertiserAsync(db, request.AdvertiserId, ct);
        AnalyticsService.ValidateRange(request.From, request.To);

        var now = clock.UtcNow;

        // An API restart during a run would otherwise leave it Running forever.
        var abandoned = await db.AttributionRuns
            .Where(r => r.TenantId == access.TenantId && r.AdvertiserId == request.AdvertiserId
                        && r.Status == AttributionRunStatus.Running && r.StartedAt < now - AbandonedAfter)
            .ToListAsync(ct);
        foreach (var stale in abandoned)
        {
            stale.Status = AttributionRunStatus.Failed;
            stale.Error = "Abandoned run recovered after a timeout.";
            stale.CompletedAt = now;
        }

        var running = await db.AttributionRuns.AnyAsync(
            r => r.TenantId == access.TenantId && r.AdvertiserId == request.AdvertiserId
                 && r.Status == AttributionRunStatus.Running, ct);
        if (running)
        {
            throw AppException.Conflict("An attribution run is already in progress for this advertiser.");
        }

        var start = request.From.ToDateTime(TimeOnly.MinValue);
        var endExclusive = request.To.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var conversions = await db.AdEvents.AsNoTracking()
            .Where(e => e.TenantId == access.TenantId && e.AdvertiserId == request.AdvertiserId
                        && e.Type == AdEventType.Conversion
                        && e.OccurredAt >= start && e.OccurredAt < endExclusive)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.EventId)
            .ToListAsync(ct);

        if (conversions.Count > MaxConversionsPerRun)
        {
            throw AppException.Unprocessable(
                $"A run is capped at {MaxConversionsPerRun} conversions; narrow the date range.");
        }

        var clickFrom = start.AddDays(-30);
        var clicks = await db.AdEvents.AsNoTracking()
            .Where(e => e.TenantId == access.TenantId && e.AdvertiserId == request.AdvertiserId
                        && e.Type == AdEventType.Click
                        && e.OccurredAt >= clickFrom && e.OccurredAt < endExclusive)
            .ToListAsync(ct);

        var clicksByUser = clicks.GroupBy(c => c.UserRef)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var journeys = new List<(AdEvent Conversion, AttributionConversionInput Input)>();
        foreach (var conversion in conversions)
        {
            var eligible = clicksByUser.TryGetValue(conversion.UserRef, out var userClicks)
                ? AttributionMath.EligibleTouches(userClicks, conversion.AdvertiserId, conversion.UserRef, conversion.OccurredAt)
                    .ToList()
                : [];
            if (eligible.Count == 0)
            {
                continue;
            }

            journeys.Add((conversion, new AttributionConversionInput(
                conversion.EventId,
                conversion.Revenue,
                eligible.Select(t => new AttributionTouchInput(t.EventId, t.CampaignId!.Value, t.OccurredAt)).ToList())));
        }

        var run = new AttributionRun
        {
            Id = Guid.NewGuid(),
            TenantId = access.TenantId,
            AdvertiserId = request.AdvertiserId,
            From = request.From,
            To = request.To,
            Status = AttributionRunStatus.Running,
            StartedAt = now,
        };
        db.AttributionRuns.Add(run);
        await db.SaveChangesAsync(ct);

        var credits = new List<AttributionCreditResult>();
        try
        {
            foreach (var batch in journeys.Chunk(BatchSize))
            {
                var result = await client.AttributeAsync(
                    batch.Select(j => j.Input).ToList(), ct);
                credits.AddRange(result);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Status = AttributionRunStatus.Failed;
            run.Error = ex is AppException app ? app.Detail ?? app.Title : "Attribution service failed.";
            run.CompletedAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
            throw new AppException(
                System.Net.HttpStatusCode.ServiceUnavailable,
                "Attribution service unavailable",
                "The recalculated credits were not saved; the previous results are unchanged.");
        }

        ValidateResults(journeys, credits);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var conversionIds = conversions.Select(c => c.EventId).ToList();
        var existing = await db.AttributionCredits
            .Where(c => c.TenantId == access.TenantId && conversionIds.Contains(c.ConversionId))
            .ToListAsync(ct);
        db.AttributionCredits.RemoveRange(existing);

        foreach (var credit in credits)
        {
            db.AttributionCredits.Add(new AttributionCredit
            {
                Id = Guid.NewGuid(),
                TenantId = access.TenantId,
                ConversionId = credit.ConversionId,
                TouchId = credit.TouchId,
                CampaignId = credit.CampaignId,
                Model = credit.Model,
                Fraction = credit.Fraction,
                Revenue = credit.Revenue,
                RunId = run.Id,
            });
        }

        run.Status = AttributionRunStatus.Succeeded;
        run.CompletedAt = clock.UtcNow;
        run.ConversionCount = credits.Select(c => c.ConversionId).Distinct().Count();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ToDto(run);
    }

    /// <summary>
    /// Rejects a Python response that does not line up with the request: every
    /// credit must belong to a sent conversion and touch, and each model's
    /// revenue for a conversion must add back to the conversion revenue.
    /// </summary>
    private static void ValidateResults(
        List<(AdEvent Conversion, AttributionConversionInput Input)> journeys,
        List<AttributionCreditResult> credits)
    {
        var byId = journeys.ToDictionary(j => j.Conversion.EventId, j => j.Input);
        foreach (var credit in credits)
        {
            if (!byId.TryGetValue(credit.ConversionId, out var input))
            {
                throw new AppException(System.Net.HttpStatusCode.BadGateway,
                    "Invalid attribution result", "A credit referenced an unknown conversion.");
            }

            if (input.Touches.All(t => t.TouchId != credit.TouchId))
            {
                throw new AppException(System.Net.HttpStatusCode.BadGateway,
                    "Invalid attribution result", "A credit referenced an unknown touch.");
            }
        }

        foreach (var (conversion, input) in journeys)
        {
            foreach (var model in Enum.GetValues<AttributionModel>())
            {
                var sum = credits
                    .Where(c => c.ConversionId == conversion.EventId && c.Model == model)
                    .Sum(c => c.Revenue);
                if (sum != input.Revenue)
                {
                    throw new AppException(System.Net.HttpStatusCode.BadGateway,
                        "Invalid attribution result",
                        $"{model} credits for conversion {conversion.EventId} sum to {sum:0.00}, expected {input.Revenue:0.00}.");
                }
            }
        }
    }

    public async Task<AttributionResultDto> ResultsAsync(
        Guid advertiserId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        AnalyticsService.ValidateRange(from, to);
        await access.RequireAdvertiserAsync(db, advertiserId, ct);

        var start = from.ToDateTime(TimeOnly.MinValue);
        var endExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var conversions = await db.AdEvents.AsNoTracking()
            .Where(e => e.TenantId == access.TenantId && e.AdvertiserId == advertiserId
                        && e.Type == AdEventType.Conversion
                        && e.OccurredAt >= start && e.OccurredAt < endExclusive)
            .Select(e => new { e.EventId, e.Revenue })
            .ToListAsync(ct);

        var creditRows = await (
                from cr in db.AttributionCredits.AsNoTracking()
                join e in db.AdEvents.AsNoTracking()
                    on new { cr.TenantId, Id = cr.ConversionId } equals new { e.TenantId, Id = e.EventId }
                where cr.TenantId == access.TenantId
                      && cr.CampaignId != Guid.Empty
                      && e.OccurredAt >= start && e.OccurredAt < endExclusive
                select new { cr.Model, cr.ConversionId, cr.CampaignId, cr.Revenue, e.AdvertiserId })
            .Where(x => x.AdvertiserId == advertiserId)
            .ToListAsync(ct);

        var summaries = Enum.GetValues<AttributionModel>().Select(model =>
        {
            var rows = creditRows.Where(c => c.Model == model).ToList();
            var attributed = rows.Select(r => r.ConversionId).Distinct().Count();
            var revenue = rows.Sum(r => r.Revenue);
            var attributedRevenueByConversion = rows.GroupBy(r => r.ConversionId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Revenue));
            var unattributedRevenue = conversions
                .Where(c => !attributedRevenueByConversion.ContainsKey(c.EventId))
                .Sum(c => c.Revenue);
            return new ModelSummary(
                model.ToApi(),
                attributed,
                revenue,
                conversions.Count - attributed,
                unattributedRevenue);
        }).ToList();

        var covering = await db.AttributionRuns.AsNoTracking()
            .Where(r => r.TenantId == access.TenantId && r.AdvertiserId == advertiserId
                        && r.Status == AttributionRunStatus.Succeeded
                        && r.From <= from && r.To >= to)
            .OrderByDescending(r => r.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var lastRun = await db.AttributionRuns.AsNoTracking()
            .Where(r => r.TenantId == access.TenantId && r.AdvertiserId == advertiserId
                        && r.Status == AttributionRunStatus.Succeeded)
            .OrderByDescending(r => r.CompletedAt)
            .Select(r => r.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var running = await db.AttributionRuns.CountAsync(
            r => r.TenantId == access.TenantId && r.AdvertiserId == advertiserId
                 && r.Status == AttributionRunStatus.Running, ct);

        var newerEvents = covering is null || await db.AdEvents.AsNoTracking()
            .AnyAsync(e => e.TenantId == access.TenantId && e.AdvertiserId == advertiserId
                           && e.ReceivedAt > covering.StartedAt, ct);

        return new AttributionResultDto(advertiserId, from, to, summaries, lastRun, newerEvents, running);
    }

    public async Task<IReadOnlyList<ConversionListItem>> ConversionsAsync(
        Guid advertiserId, DateOnly from, DateOnly to, AttributionModel model, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        AnalyticsService.ValidateRange(from, to);
        await access.RequireAdvertiserAsync(db, advertiserId, ct);

        var start = from.ToDateTime(TimeOnly.MinValue);
        var endExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var conversions = await db.AdEvents.AsNoTracking()
            .Where(e => e.TenantId == access.TenantId && e.AdvertiserId == advertiserId
                        && e.Type == AdEventType.Conversion
                        && e.OccurredAt >= start && e.OccurredAt < endExclusive)
            .OrderByDescending(e => e.OccurredAt)
            .Take(20)
            .Select(e => new { e.EventId, e.OccurredAt, e.Revenue })
            .ToListAsync(ct);

        var ids = conversions.Select(c => c.EventId).ToList();
        var credits = await db.AttributionCredits.AsNoTracking()
            .Where(c => c.TenantId == access.TenantId && c.Model == model && ids.Contains(c.ConversionId))
            .ToListAsync(ct);
        var campaignIds = credits.Select(c => c.CampaignId).Distinct().ToList();
        var names = await db.Campaigns.AsNoTracking()
            .Where(c => campaignIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        return conversions.Select(c =>
        {
            var share = credits.Where(x => x.ConversionId == c.EventId)
                .OrderByDescending(x => x.Fraction).FirstOrDefault();
            return new ConversionListItem(
                c.EventId, c.OccurredAt, c.Revenue, share is not null,
                share is null ? null : names.GetValueOrDefault(share.CampaignId, "Campaign"));
        }).ToList();
    }

    public async Task<JourneyDto> JourneyAsync(
        Guid conversionId, AttributionModel model, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        var conversion = await db.AdEvents.AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == access.TenantId && e.EventId == conversionId
                                      && e.Type == AdEventType.Conversion, ct)
            ?? throw AppException.NotFound("Conversion");

        if (access.ViewerAdvertiserId is { } own && own != conversion.AdvertiserId)
        {
            throw AppException.NotFound("Conversion");
        }

        var clicks = await db.AdEvents.AsNoTracking()
            .Where(e => e.TenantId == access.TenantId && e.AdvertiserId == conversion.AdvertiserId
                        && e.Type == AdEventType.Click
                        && e.OccurredAt >= conversion.OccurredAt.AddDays(-30)
                        && e.OccurredAt < conversion.OccurredAt)
            .ToListAsync(ct);

        var eligible = AttributionMath.EligibleTouches(
            clicks, conversion.AdvertiserId, conversion.UserRef, conversion.OccurredAt).ToList();

        var credits = await db.AttributionCredits.AsNoTracking()
            .Where(c => c.TenantId == access.TenantId && c.ConversionId == conversionId && c.Model == model)
            .ToListAsync(ct);

        var campaignIds = eligible.Select(e => e.CampaignId!.Value).Distinct().ToList();
        var names = await db.Campaigns.AsNoTracking()
            .Where(c => campaignIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        return new JourneyDto(
            conversion.EventId, conversion.OccurredAt, conversion.Revenue, model.ToApi(),
            eligible.Select((touch, index) =>
            {
                var credit = credits.FirstOrDefault(c => c.TouchId == touch.EventId);
                return new JourneyTouch(
                    touch.EventId,
                    touch.CampaignId!.Value,
                    names.GetValueOrDefault(touch.CampaignId.Value, "Campaign"),
                    touch.OccurredAt,
                    credit?.Revenue,
                    credit?.Fraction);
            }).ToList());
    }

    private static AttributionRunDto ToDto(AttributionRun run) => new(
        run.Id, run.AdvertiserId, run.From, run.To, run.Status.ToString(),
        run.StartedAt, run.CompletedAt, run.ConversionCount, run.Error);
}
