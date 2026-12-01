using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

/// <summary>
/// Dashboard metrics, trends and budget suggestions. Spend comes only from the
/// ledger, revenue only from conversion events through attribution credits.
/// Daily buckets use UTC dates.
/// </summary>
public sealed class AnalyticsService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock)
{
    private sealed record PeriodData(
        MetricSet Metrics,
        Dictionary<DateOnly, decimal> SpendByDay,
        Dictionary<DateOnly, decimal> RevenueByDay,
        Dictionary<DateOnly, int> ImpressionsByDay,
        Dictionary<DateOnly, int> ClicksByDay,
        Dictionary<DateOnly, int> ConversionsByDay,
        Dictionary<Guid, decimal> SpendByCampaign,
        Dictionary<Guid, decimal> RevenueByCampaign,
        Dictionary<Guid, int> ConversionsByCampaign,
        Dictionary<Guid, int> ImpressionsByCampaign,
        Dictionary<Guid, int> ClicksByCampaign);

    public async Task<DashboardResponse> GetDashboardAsync(DashboardRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        ValidateRange(request.From, request.To);

        var advertiserId = access.ViewerAdvertiserId ?? request.AdvertiserId;
        string? advertiserName = null;
        if (advertiserId is { } id)
        {
            advertiserName = await db.Advertisers.AsNoTracking()
                .Where(a => a.Id == id && a.TenantId == access.TenantId)
                .Select(a => a.Name).FirstOrDefaultAsync(ct)
                ?? throw AppException.NotFound("Advertiser");
        }

        var campaigns = await ScopedCampaignsAsync(access, advertiserId, request.Channel, ct);
        var campaignIds = campaigns.Keys.ToList();
        var channels = campaigns.Values.ToDictionary(c => c.Id, c => c.Channel);

        var current = await ComputeAsync(
            access, campaignIds, request.From, request.To, request.Model, ct);
        var length = request.To.DayNumber - request.From.DayNumber + 1;
        var previousTo = request.From.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(length - 1));
        var previous = await ComputeAsync(
            access, campaignIds, previousFrom, previousTo, request.Model, ct);

        var trend = new List<TrendPoint>();
        for (var day = request.From; day <= request.To; day = day.AddDays(1))
        {
            trend.Add(new TrendPoint(
                day,
                current.SpendByDay.GetValueOrDefault(day),
                current.RevenueByDay.GetValueOrDefault(day),
                current.ImpressionsByDay.GetValueOrDefault(day),
                current.ClicksByDay.GetValueOrDefault(day),
                current.ConversionsByDay.GetValueOrDefault(day)));
        }

        var channelRows = Enum.GetValues<Channel>()
            .Select(channel =>
            {
                var ids = campaigns.Values.Where(c => c.Channel == channel).Select(c => c.Id).ToHashSet();
                if (ids.Count == 0)
                {
                    return null;
                }

                var spend = ids.Sum(id => current.SpendByCampaign.GetValueOrDefault(id));
                var revenue = ids.Sum(id => current.RevenueByCampaign.GetValueOrDefault(id));
                var impressions = ids.Sum(id => current.ImpressionsByCampaign.GetValueOrDefault(id));
                var clicks = ids.Sum(id => current.ClicksByCampaign.GetValueOrDefault(id));
                var conversions = ids.Sum(id => current.ConversionsByCampaign.GetValueOrDefault(id));
                return new ChannelRow(
                    channel.ToApi(), spend, revenue, impressions, clicks, conversions,
                    Metrics.Ctr(clicks, impressions), Metrics.Roas(revenue, spend));
            })
            .Where(row => row is not null)
            .Cast<ChannelRow>()
            .OrderByDescending(row => row.Spend)
            .ToList();

        var top = campaigns.Values
            .Select(c =>
            {
                var spend = current.SpendByCampaign.GetValueOrDefault(c.Id);
                var revenue = current.RevenueByCampaign.GetValueOrDefault(c.Id);
                return new CampaignRow(
                    c.Id, c.Name, c.Channel.ToApi(), c.Status.ToApi(), c.Budget, spend, revenue,
                    current.ConversionsByCampaign.GetValueOrDefault(c.Id),
                    Metrics.Roas(revenue, spend),
                    c.Budget <= 0 ? 0 : Math.Round(spend / c.Budget * 100m, 2));
            })
            .OrderByDescending(row => row.Spent)
            .ThenBy(row => row.Name)
            .Take(5)
            .ToList();

        var attribution = await AttributionStatusAsync(access, advertiserId, request.Model, ct);

        var spendBounds = campaigns.Values
            .Select(c => current.SpendByCampaign.GetValueOrDefault(c.Id))
            .ToList();

        return new DashboardResponse(
            request.From, request.To, advertiserName,
            request.Channel?.ToApi(), request.Model.ToApi(), "UTC",
            new DashboardTotals(current.Metrics, previous.Metrics, Change(current.Metrics, previous.Metrics)),
            trend, channelRows, top, BuildSpendBuckets(spendBounds), attribution);
    }

    /// <summary>Metrics and trend for one campaign, used by the detail screen and the assistant.</summary>
    public async Task<CampaignPerformanceDto> GetCampaignPerformanceAsync(
        Guid campaignId, DateOnly from, DateOnly to, AttributionModel model, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        ValidateRange(from, to);
        var campaign = await access.RequireCampaignAsync(db, campaignId, ct);
        var data = await ComputeAsync(access, [campaignId], from, to, model, ct);

        var spend = data.SpendByCampaign.GetValueOrDefault(campaignId);
        var revenue = data.RevenueByCampaign.GetValueOrDefault(campaignId);
        var row = new CampaignRow(
            campaign.Id, campaign.Name, campaign.Channel.ToApi(), campaign.Status.ToApi(),
            campaign.Budget, spend, revenue,
            data.ConversionsByCampaign.GetValueOrDefault(campaignId),
            Metrics.Roas(revenue, spend),
            campaign.Budget <= 0 ? 0 : Math.Round(spend / campaign.Budget * 100m, 2));

        var trend = new List<TrendPoint>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            trend.Add(new TrendPoint(
                day, data.SpendByDay.GetValueOrDefault(day), data.RevenueByDay.GetValueOrDefault(day),
                data.ImpressionsByDay.GetValueOrDefault(day), data.ClicksByDay.GetValueOrDefault(day),
                data.ConversionsByDay.GetValueOrDefault(day)));
        }

        return new CampaignPerformanceDto(row, data.Metrics, trend, from, to, model.ToApi());
    }

    public async Task<BudgetSuggestionResponse> GetBudgetSuggestionsAsync(
        Guid advertiserId, AttributionModel model, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        if (access.ViewerAdvertiserId is { } own && own != advertiserId)
        {
            throw AppException.NotFound("Advertiser");
        }

        await access.RequireAdvertiserAsync(db, advertiserId, ct);

        var today = DateOnly.FromDateTime(clock.UtcNow);
        var from = today.AddDays(-29);
        var campaigns = await db.Campaigns.AsNoTracking()
            .Where(c => c.TenantId == access.TenantId && c.AdvertiserId == advertiserId
                        && c.Status == CampaignStatus.Active)
            .ToListAsync(ct);

        var ids = campaigns.Select(c => c.Id).ToList();
        var stats = await db.DailyCampaignStats.AsNoTracking()
            .Where(s => s.TenantId == access.TenantId && ids.Contains(s.CampaignId)
                        && s.Date >= from && s.Date <= today)
            .GroupBy(s => s.CampaignId)
            .Select(g => new { CampaignId = g.Key, Clicks = g.Sum(x => x.Clicks), Impressions = g.Sum(x => x.Impressions) })
            .ToDictionaryAsync(x => x.CampaignId, ct);

        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var revenueRows = await (
                from cr in db.AttributionCredits.AsNoTracking()
                join e in db.AdEvents.AsNoTracking()
                    on new { cr.TenantId, Id = cr.ConversionId } equals new { e.TenantId, Id = e.EventId }
                where cr.TenantId == access.TenantId && cr.Model == model
                      && ids.Contains(cr.CampaignId)
                      && e.OccurredAt >= start && e.OccurredAt < end
                group cr.Revenue by cr.CampaignId)
            .Select(g => new { CampaignId = g.Key, Revenue = g.Sum() })
            .ToDictionaryAsync(x => x.CampaignId, x => x.Revenue, ct);

        var inputs = campaigns
            .Where(c => c.Spent > 0 && stats.GetValueOrDefault(c.Id)?.Clicks >= 100)
            .Select(c =>
            {
                var revenue = revenueRows.GetValueOrDefault(c.Id);
                return new BudgetSuggestionInput(
                    c.Id, c.Name, c.Spent, stats[c.Id].Clicks, revenue, Metrics.Roas(revenue, c.Spent));
            })
            .Where(i => i.Roas is not null)
            .OrderBy(i => i.Roas)
            .ToList();

        var status = await AttributionStatusAsync(access, advertiserId, model, ct);
        if (status.Stale)
        {
            return new BudgetSuggestionResponse(
                false,
                "Attribution is stale for this advertiser, so budget suggestions are skipped until it is recalculated.",
                null, null, null, null, null, null, null, inputs);
        }

        if (inputs.Count < 2)
        {
            return new BudgetSuggestionResponse(
                false,
                "Needs at least two active campaigns with 100+ clicks, spend above zero and a ROAS value.",
                null, null, null, null, null, null, null, inputs);
        }

        var lowest = inputs[0];
        var highest = inputs[^1];
        if (lowest.Roas >= 1m || highest.Roas <= 1m)
        {
            return new BudgetSuggestionResponse(
                false,
                "No move suggested: the weakest campaign is not below ROAS 1 while the strongest is above it.",
                null, null, null, null, null, lowest.Roas, highest.Roas, inputs);
        }

        var lowestCampaign = campaigns.First(c => c.Id == lowest.CampaignId);
        var unused = lowestCampaign.Budget - lowestCampaign.Spent;
        var move = decimal.Round(unused * 0.10m, 2);
        if (move <= 0)
        {
            return new BudgetSuggestionResponse(
                false,
                "No move suggested: the weakest campaign has no unused budget.",
                null, null, null, null, null, lowest.Roas, highest.Roas, inputs);
        }

        return new BudgetSuggestionResponse(
            true,
            $"Move 10% of {lowest.Name}'s unused budget ({move:0.00} INR) to {highest.Name}. "
            + "Rule-based on last 30 days. Past results do not predict returns. Nothing is applied automatically.",
            lowest.CampaignId, lowest.Name, highest.CampaignId, highest.Name, move,
            lowest.Roas, highest.Roas, inputs);
    }

    private static IReadOnlyList<SpendBucketDto> BuildSpendBuckets(IReadOnlyList<decimal> spends)
    {
        var positive = spends.Where(s => s > 0).OrderBy(s => s).ToList();
        if (positive.Count == 0)
        {
            return [];
        }

        var max = positive[^1];
        var targetBuckets = positive.Count < 6 ? 4 : 5;
        var rawWidth = max / targetBuckets;
        var width = NiceWidth(rawWidth);
        if (width <= 0)
        {
            width = max > 0 ? max : 1m;
        }

        var bucketCount = (int)Math.Ceiling(max / width);
        if (bucketCount < 1)
        {
            bucketCount = 1;
        }

        var result = new List<SpendBucketDto>(bucketCount);
        for (var i = 0; i < bucketCount; i++)
        {
            var min = i * width;
            var maxEdge = (i + 1) * width;
            var isLast = i == bucketCount - 1;

            var items = positive.Where(s => s >= min && (isLast ? s <= maxEdge : s < maxEdge)).ToList();
            var total = items.Sum();
            result.Add(new SpendBucketDto(
                $"{CompactInr(min)}–{CompactInr(maxEdge)}",
                min,
                maxEdge,
                items.Count,
                total));
        }

        // Drop trailing empty buckets so we don't show zeros at the tail.
        while (result.Count > 1 && result[^1].CampaignCount == 0 && result[^1].TotalSpend == 0)
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    private static decimal NiceWidth(decimal raw)
    {
        if (raw <= 0)
        {
            return 1m;
        }

        var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)raw)));
        if (magnitude <= 0)
        {
            magnitude = 1m;
        }
        var normalized = raw / magnitude;
        decimal nice = normalized switch
        {
            <= 1m => 1m,
            <= 2m => 2m,
            <= 2.5m => 2.5m,
            <= 5m => 5m,
            _ => 10m
        };
        return nice * magnitude;
    }

    private static string CompactInr(decimal value)
    {
        if (value >= 10_000_000m) return $"₹{value / 10_000_000m:0.##}Cr";
        if (value >= 100_000m) return $"₹{value / 100_000m:0.##}L";
        if (value >= 1_000m) return $"₹{value / 1_000m:0.##}k";
        return $"₹{value:0}";
    }

    public async Task<AttributionStatusDto> AttributionStatusAsync(
        AccessScope access, Guid? advertiserId, AttributionModel model, CancellationToken ct)
    {
        var runs = db.AttributionRuns.AsNoTracking()
            .Where(r => r.TenantId == access.TenantId && r.Status == AttributionRunStatus.Succeeded);
        if (advertiserId is { } id)
        {
            runs = runs.Where(r => r.AdvertiserId == id);
        }

        var last = await runs.OrderByDescending(r => r.CompletedAt)
            .Select(r => new { r.StartedAt, r.CompletedAt })
            .FirstOrDefaultAsync(ct);

        if (last?.CompletedAt is null)
        {
            return new AttributionStatusDto(model.ToApi(), null, Stale: true);
        }

        var events = db.AdEvents.AsNoTracking().Where(e => e.TenantId == access.TenantId);
        if (advertiserId is { } adv)
        {
            events = events.Where(e => e.AdvertiserId == adv);
        }

        var newer = await events.AnyAsync(e => e.ReceivedAt > last.StartedAt, ct);
        return new AttributionStatusDto(model.ToApi(), last.CompletedAt, newer);
    }

    private async Task<Dictionary<Guid, Campaign>> ScopedCampaignsAsync(
        AccessScope access, Guid? advertiserId, Channel? channel, CancellationToken ct)
    {
        var query = access.Campaigns(db);
        if (advertiserId is { } id)
        {
            query = query.Where(c => c.AdvertiserId == id);
        }

        if (channel is { } ch)
        {
            query = query.Where(c => c.Channel == ch);
        }

        var rows = await query.ToListAsync(ct);
        return rows.ToDictionary(c => c.Id);
    }

    private async Task<PeriodData> ComputeAsync(
        AccessScope access, List<Guid> campaignIds, DateOnly from, DateOnly to,
        AttributionModel model, CancellationToken ct)
    {
        var empty = new PeriodData(
            new MetricSet(0, 0, 0, 0, null, null, 0, null, null, null),
            [], [], [], [], [], [], [], [], [], []);

        if (campaignIds.Count == 0)
        {
            return empty;
        }

        var start = from.ToDateTime(TimeOnly.MinValue);
        var endExclusive = to.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var spendRows = await db.SpendEntries.AsNoTracking()
            .Where(s => s.TenantId == access.TenantId && campaignIds.Contains(s.CampaignId)
                        && s.OccurredAt >= start && s.OccurredAt < endExclusive)
            .Select(s => new { s.CampaignId, s.Amount, s.OccurredAt })
            .ToListAsync(ct);

        var stats = await db.DailyCampaignStats.AsNoTracking()
            .Where(s => s.TenantId == access.TenantId && campaignIds.Contains(s.CampaignId)
                        && s.Date >= from && s.Date <= to)
            .Select(s => new { s.CampaignId, s.Date, s.Impressions, s.Clicks })
            .ToListAsync(ct);

        var creditRows = await (
                from cr in db.AttributionCredits.AsNoTracking()
                join e in db.AdEvents.AsNoTracking()
                    on new { cr.TenantId, Id = cr.ConversionId } equals new { e.TenantId, Id = e.EventId }
                where cr.TenantId == access.TenantId && cr.Model == model
                      && campaignIds.Contains(cr.CampaignId)
                      && e.Type == AdEventType.Conversion
                      && e.OccurredAt >= start && e.OccurredAt < endExclusive
                select new { cr.ConversionId, cr.CampaignId, cr.Revenue, e.OccurredAt })
            .ToListAsync(ct);

        var spendByDay = spendRows
            .GroupBy(s => DateOnly.FromDateTime(s.OccurredAt))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var revenueByDay = creditRows
            .GroupBy(c => DateOnly.FromDateTime(c.OccurredAt))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Revenue));
        var impressionsByDay = stats
            .GroupBy(s => s.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Impressions));
        var clicksByDay = stats
            .GroupBy(s => s.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Clicks));
        var conversionsByDay = creditRows
            .GroupBy(c => DateOnly.FromDateTime(c.OccurredAt))
            .ToDictionary(g => g.Key, g => g.Select(x => x.ConversionId).Distinct().Count());

        var spendByCampaign = spendRows.GroupBy(s => s.CampaignId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var revenueByCampaign = creditRows.GroupBy(c => c.CampaignId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Revenue));
        var conversionsByCampaign = creditRows
            .GroupBy(c => c.CampaignId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ConversionId).Distinct().Count());
        var impressionsByCampaign = stats.GroupBy(s => s.CampaignId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Impressions));
        var clicksByCampaign = stats.GroupBy(s => s.CampaignId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Clicks));

        var spend = spendRows.Sum(s => s.Amount);
        var revenue = creditRows.Sum(c => c.Revenue);
        var impressions = stats.Sum(s => s.Impressions);
        var clicks = stats.Sum(s => s.Clicks);
        var conversions = creditRows.Select(c => c.ConversionId).Distinct().Count();

        var metrics = new MetricSet(
            spend, revenue, impressions, clicks,
            Metrics.Ctr(clicks, impressions), Metrics.Cpc(spend, clicks), conversions,
            Metrics.Cpa(spend, conversions), Metrics.Roas(revenue, spend), Metrics.Roi(revenue, spend));

        return new PeriodData(
            metrics, spendByDay, revenueByDay, impressionsByDay, clicksByDay, conversionsByDay,
            spendByCampaign, revenueByCampaign,
            conversionsByCampaign, impressionsByCampaign, clicksByCampaign);
    }

    private static IReadOnlyDictionary<string, decimal?> Change(MetricSet current, MetricSet previous)
    {
        static decimal? Percent(decimal? now, decimal? before) =>
            before is null || before == 0 || now is null
                ? null
                : decimal.Round((now.Value - before.Value) / before.Value * 100m, 2);

        return new Dictionary<string, decimal?>
        {
            ["spend"] = Percent(current.Spend, previous.Spend),
            ["revenue"] = Percent(current.Revenue, previous.Revenue),
            ["conversions"] = Percent(current.Conversions, previous.Conversions),
            ["impressions"] = Percent(current.Impressions, previous.Impressions),
            ["clicks"] = Percent(current.Clicks, previous.Clicks),
            ["ctr"] = Percent(current.Ctr, previous.Ctr),
            ["cpc"] = Percent(current.Cpc, previous.Cpc),
            ["cpa"] = Percent(current.Cpa, previous.Cpa),
            ["roas"] = Percent(current.Roas, previous.Roas),
            ["roi"] = Percent(current.Roi, previous.Roi),
        };
    }

    public static void ValidateRange(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw AppException.Validation("The end date cannot precede the start date.", "to");
        }

        if (to.DayNumber - from.DayNumber + 1 > 366)
        {
            throw AppException.Validation("Dashboard ranges are at most 366 days.", "to");
        }
    }
}
