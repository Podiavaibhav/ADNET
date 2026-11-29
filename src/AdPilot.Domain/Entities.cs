namespace AdPilot.Domain;

/// <summary>Marker for rows that belong to exactly one agency.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; }
}

public class Tenant
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class User : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    /// <summary>Set only for an advertiser viewer: exactly one advertiser.</summary>
    public Guid? AdvertiserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = Roles.AdvertiserViewer;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? ReplacedByHash { get; set; }
}

public class ApiKey : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Prefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public class Advertiser : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class Campaign : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid AdvertiserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Channel Channel { get; set; }
    public CampaignStatus Status { get; set; } = CampaignStatus.Draft;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public decimal Budget { get; set; }
    public decimal Spent { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateTime CreatedAt { get; set; }

    /// <summary>Remaining budget, never negative because the ledger enforces the cap.</summary>
    public decimal Remaining => Budget - Spent;

    public decimal BudgetUsedPercent =>
        Budget <= 0 ? 0 : Math.Round(Spent / Budget * 100m, 2);
}

public class SpendEntry : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CampaignId { get; set; }
    public decimal Amount { get; set; }
    public DateTime OccurredAt { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public Guid? ActorId { get; set; }
}

public class AdEvent : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    /// <summary>Client supplied idempotency id, unique per tenant.</summary>
    public Guid EventId { get; set; }
    public AdEventType Type { get; set; }
    public Guid AdvertiserId { get; set; }
    public Guid? CampaignId { get; set; }
    public string UserRef { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public DateTime OccurredAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
}

public class DailyCampaignStat : ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid CampaignId { get; set; }
    public DateOnly Date { get; set; }
    public int Impressions { get; set; }
    public int Clicks { get; set; }
}

public class AttributionCredit : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ConversionId { get; set; }
    public Guid TouchId { get; set; }
    public Guid CampaignId { get; set; }
    public AttributionModel Model { get; set; }
    public decimal Fraction { get; set; }
    public decimal Revenue { get; set; }
    public Guid RunId { get; set; }
}

public class AttributionRun : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid AdvertiserId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public AttributionRunStatus Status { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int ConversionCount { get; set; }
    public string? Error { get; set; }
}

public class FailedEvent : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EventId { get; set; }
    public string Payload { get; set; } = string.Empty;
    /// <summary>Kept so a manual retry continues the original trace.</summary>
    public string CorrelationId { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public FailedEventStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AuditLog : ITenantOwned
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Entity { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Changes { get; set; } = "{}";
    public DateTime At { get; set; }
}
