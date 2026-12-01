using System.ComponentModel.DataAnnotations;
using AdPilot.Domain;

namespace AdPilot.Application.Dtos;

// ---------- Auth ----------

public sealed class LoginRequest
{
    [Required, EmailAddress]
    public string Email { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;
}

public sealed record UserSummary(
    Guid Id,
    string Email,
    string Role,
    Guid TenantId,
    string TenantName,
    Guid? AdvertiserId,
    string? AdvertiserName);

public sealed record LoginResponse(string AccessToken, int ExpiresIn, UserSummary User);

// ---------- Admin ----------

public sealed record UserDto(
    Guid Id,
    string Email,
    string Role,
    bool IsActive,
    Guid? AdvertiserId,
    string? AdvertiserName,
    DateTime CreatedAt);

public sealed record CreateUserRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(12)] string Password,
    [Required] string Role,
    Guid? AdvertiserId);

public sealed record UpdateUserRequest(
    string? Role,
    bool? IsActive,
    Guid? AdvertiserId,
    bool ClearAdvertiser,
    string? Password);

public sealed record ApiKeyDto(Guid Id, string Prefix, DateTime CreatedAt, DateTime? RevokedAt, bool IsActive);

public sealed record CreatedApiKeyDto(Guid Id, string Prefix, string Key, DateTime CreatedAt);

// ---------- Advertisers ----------

public sealed record AdvertiserDto(Guid Id, string Name, bool IsActive, DateTime CreatedAt, int CampaignCount);

public sealed record AdvertiserRequest(
    [Required] string Name,
    bool IsActive = true);

// ---------- Campaigns ----------

public sealed record CampaignDto(
    Guid Id,
    Guid AdvertiserId,
    string AdvertiserName,
    string Name,
    string Channel,
    string Status,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal Budget,
    decimal Spent,
    decimal Remaining,
    decimal BudgetUsedPercent,
    string RowVersion,
    DateTime CreatedAt,
    IReadOnlyList<string> AllowedStatuses);

public sealed record CampaignRequest(
    [Required] string Name,
    Guid AdvertiserId,
    [Required] string Channel,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal Budget,
    string? RowVersion);

public sealed record CampaignStatusRequest(
    [Required] string Status,
    string? RowVersion);

public sealed record CampaignDetailDto(
    CampaignDto Campaign,
    IReadOnlyList<SpendEntryDto> Spend,
    DeliveryPoint[] Delivery,
    int SpendEntryCount);

public sealed record DeliveryPoint(DateOnly Date, int Impressions, int Clicks);

public sealed record SpendEntryDto(
    Guid Id,
    decimal Amount,
    DateTime OccurredAt,
    string IdempotencyKey);

public sealed record RecordSpendRequest(decimal Amount);

public sealed record RecordSpendResponse(
    Guid EntryId,
    decimal Amount,
    decimal Spent,
    decimal Budget,
    DateTime OccurredAt,
    bool Replayed);

// ---------- Events ----------

public sealed record IngestEventDto(
    Guid EventId,
    string Type,
    Guid AdvertiserId,
    Guid? CampaignId,
    string? UserRef,
    decimal? Revenue,
    DateTime OccurredAt);

public sealed record IngestBatchRequest(IReadOnlyList<IngestEventDto>? Events);

public sealed record IngestResponse(int Accepted, string CorrelationId);

public sealed record FailedEventDto(
    Guid Id,
    Guid EventId,
    string Reason,
    int Attempts,
    string Status,
    DateTime CreatedAt,
    string Payload);

// ---------- Analytics ----------

public sealed record DashboardRequest(
    DateOnly From,
    DateOnly To,
    Guid? AdvertiserId,
    Channel? Channel,
    AttributionModel Model);

public sealed record MetricSet(
    decimal Spend,
    decimal Revenue,
    int Impressions,
    int Clicks,
    decimal? Ctr,
    decimal? Cpc,
    int Conversions,
    decimal? Cpa,
    decimal? Roas,
    decimal? Roi);

public sealed record DashboardTotals(
    MetricSet Current,
    MetricSet Previous,
    IReadOnlyDictionary<string, decimal?> Change);

public sealed record TrendPoint(DateOnly Date, decimal Spend, decimal Revenue, int Impressions, int Clicks, int Conversions);

public sealed record ChannelRow(
    string Channel,
    decimal Spend,
    decimal Revenue,
    int Impressions,
    int Clicks,
    int Conversions,
    decimal? Ctr,
    decimal? Roas);

public sealed record CampaignRow(
    Guid Id,
    string Name,
    string Channel,
    string Status,
    decimal Budget,
    decimal Spent,
    decimal Revenue,
    int Conversions,
    decimal? Roas,
    decimal BudgetUsedPercent);

public sealed record AttributionStatusDto(string Model, DateTime? CalculatedAt, bool Stale);

public sealed record SpendBucketDto(
    string Label,
    decimal Min,
    decimal Max,
    int CampaignCount,
    decimal TotalSpend);

public sealed record DashboardResponse(
    DateOnly From,
    DateOnly To,
    string? AdvertiserName,
    string? Channel,
    string Model,
    string TimeZone,
    DashboardTotals Totals,
    IReadOnlyList<TrendPoint> Trend,
    IReadOnlyList<ChannelRow> Channels,
    IReadOnlyList<CampaignRow> TopCampaigns,
    IReadOnlyList<SpendBucketDto> SpendBuckets,
    AttributionStatusDto Attribution);

public sealed record CampaignPerformanceDto(
    CampaignRow Campaign,
    MetricSet Metrics,
    IReadOnlyList<TrendPoint> Trend,
    DateOnly From,
    DateOnly To,
    string Model);

public sealed record AttributionRunRequest(Guid AdvertiserId, DateOnly From, DateOnly To);

public sealed record AttributionRunDto(
    Guid Id,
    Guid AdvertiserId,
    DateOnly From,
    DateOnly To,
    string Status,
    DateTime StartedAt,
    DateTime? CompletedAt,
    int ConversionCount,
    string? Error);

public sealed record ModelSummary(string Model, int Conversions, decimal Revenue, int UnattributedConversions, decimal UnattributedRevenue);

public sealed record AttributionResultDto(
    Guid AdvertiserId,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<ModelSummary> Models,
    DateTime? LastRunAt,
    bool Stale,
    int RunsRunning);

public sealed record ConversionListItem(
    Guid ConversionId,
    DateTime OccurredAt,
    decimal Revenue,
    bool Attributed,
    string? CampaignName);

public sealed record JourneyTouch(Guid EventId, Guid CampaignId, string CampaignName, DateTime OccurredAt, decimal? Revenue, decimal? Fraction);

public sealed record JourneyDto(
    Guid ConversionId,
    DateTime ConversionAt,
    decimal Revenue,
    string Model,
    IReadOnlyList<JourneyTouch> Touches);

public sealed record BudgetSuggestionRequest(Guid AdvertiserId);

public sealed record BudgetSuggestionResponse(
    bool HasSuggestion,
    string? Reason,
    Guid? FromCampaignId,
    string? FromCampaignName,
    Guid? ToCampaignId,
    string? ToCampaignName,
    decimal? MoveAmount,
    decimal? LowestRoas,
    decimal? HighestRoas,
    IReadOnlyList<BudgetSuggestionInput> Inputs);

public sealed record BudgetSuggestionInput(Guid CampaignId, string Name, decimal Spend, int Clicks, decimal Revenue, decimal? Roas);

public sealed record AuditLogDto(
    long Id,
    DateTime At,
    Guid? ActorId,
    string? ActorEmail,
    string Action,
    string Entity,
    string EntityId,
    string Changes);

// ---------- Assistant ----------

public sealed record AssistantHistoryMessage(string Role, string Content);

public sealed record AssistantChatRequest(
    string? Message,
    IReadOnlyList<AssistantHistoryMessage>? History,
    AssistantFilters? Filters);

public sealed record AssistantFilters(DateOnly? From, DateOnly? To, Guid? AdvertiserId, string? Channel, string? Model);

public sealed record AssistantCard(
    string Type,
    string Title,
    string? Subtitle,
    IReadOnlyList<AssistantCardRow> Rows,
    IReadOnlyList<AssistantChart>? Charts = null);

/// <summary>
/// A server-built chart specification. Kinds: line, bar, hbar, donut, funnel, formula.
/// Values come straight from the same services as the REST API; the client only draws them.
/// </summary>
public sealed record AssistantChart(
    string Kind,
    string Title,
    string? Unit,
    IReadOnlyList<string> Labels,
    IReadOnlyList<AssistantSeries> Series,
    string? Summary = null);

public sealed record AssistantSeries(string Name, IReadOnlyList<decimal> Values);

public sealed record AssistantCardRow(string Label, string Value, string? Detail);

public sealed record AssistantChatResponse(
    string Answer,
    IReadOnlyList<AssistantCard> Cards,
    IReadOnlyList<string> Assumptions,
    string Mode,
    string CorrelationId,
    IReadOnlyList<string> Suggestions,
    string? Clarification = null);
