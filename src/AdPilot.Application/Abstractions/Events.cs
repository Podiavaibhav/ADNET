using AdPilot.Domain;

namespace AdPilot.Application.Abstractions;

/// <summary>One validated event, ready for the broker.</summary>
public sealed record EventMessage(
    Guid TenantId,
    Guid EventId,
    AdEventType Type,
    Guid AdvertiserId,
    Guid? CampaignId,
    string UserRef,
    decimal Revenue,
    DateTime OccurredAt,
    string Payload,
    string PayloadHash,
    string CorrelationId);

/// <summary>
/// Publisher confirms are required: the API only answers 202 after every
/// message has been confirmed and routed.
/// </summary>
public interface IEventPublisher
{
    Task PublishAsync(IReadOnlyList<EventMessage> messages, CancellationToken ct);
}

public sealed record AttributionTouchInput(Guid TouchId, Guid CampaignId, DateTime OccurredAt);

public sealed record AttributionConversionInput(
    Guid ConversionId, decimal Revenue, IReadOnlyList<AttributionTouchInput> Touches);

public sealed record AttributionCreditResult(
    Guid ConversionId,
    AttributionModel Model,
    Guid TouchId,
    Guid CampaignId,
    decimal Fraction,
    decimal Revenue);

public interface IAttributionClient
{
    Task<IReadOnlyList<AttributionCreditResult>> AttributeAsync(
        IReadOnlyList<AttributionConversionInput> conversions, CancellationToken ct);
}
