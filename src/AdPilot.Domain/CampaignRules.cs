namespace AdPilot.Domain;

/// <summary>
/// Lifecycle, validation and metric rules from spec sections 3 and 4. These live
/// in the domain so the API, the worker and the assistant share one answer.
/// </summary>
public static class CampaignRules
{
    private static readonly Dictionary<CampaignStatus, CampaignStatus[]> Allowed = new()
    {
        [CampaignStatus.Draft] = [CampaignStatus.Active],
        [CampaignStatus.Active] = [CampaignStatus.Paused, CampaignStatus.Completed],
        [CampaignStatus.Paused] = [CampaignStatus.Active, CampaignStatus.Completed],
        [CampaignStatus.Completed] = [],
    };

    public static bool CanTransition(CampaignStatus from, CampaignStatus to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static IReadOnlyList<CampaignStatus> NextStatuses(CampaignStatus from) =>
        Allowed[from];

    /// <summary>Completed campaigns are read-only apart from viewing.</summary>
    public static bool IsEditable(CampaignStatus status) => status != CampaignStatus.Completed;

    public static string? ValidateDates(DateOnly start, DateOnly end) =>
        end < start ? "End date cannot precede start date." : null;

    public static string? ValidateBudget(decimal budget, decimal alreadySpent) =>
        budget <= 0
            ? "Budget must be positive."
            : budget < alreadySpent
                ? "Budget cannot be below recorded spend."
                : null;

    public static string? ValidateSpend(decimal amount) =>
        amount <= 0
            ? "Spend amount must be positive."
            : decimal.Round(amount, 2) != amount
                ? "Spend amount allows at most two decimals."
                : null;

    public static string? ValidateName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Length is < 1 or > 120
            ? "Name must be 1 to 120 characters."
            : null;

    /// <summary>Only a draft with no events and no spend may be deleted.</summary>
    public static bool CanDelete(CampaignStatus status, bool hasEventsOrSpend) =>
        status == CampaignStatus.Draft && !hasEventsOrSpend;
}

/// <summary>
/// Metric formulas. A zero denominator is null, which the UI renders as a dash.
/// </summary>
public static class Metrics
{
    public static decimal? Ctr(int clicks, int impressions) =>
        impressions <= 0 ? null : decimal.Round((decimal)clicks / impressions, 6);

    public static decimal? Cpc(decimal spend, int clicks) =>
        clicks <= 0 ? null : decimal.Round(spend / clicks, 2);

    public static decimal? Cpa(decimal spend, int conversions) =>
        conversions <= 0 ? null : decimal.Round(spend / conversions, 2);

    public static decimal? Roas(decimal revenue, decimal spend) =>
        spend <= 0 ? null : decimal.Round(revenue / spend, 4);

    public static decimal? Roi(decimal revenue, decimal spend) =>
        spend <= 0 ? null : decimal.Round((revenue - spend) / spend, 4);
}
