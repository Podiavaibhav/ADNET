using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;

namespace AdPilot.Application.Services;

/// <summary>
/// Validates a batch and publishes one persistent message per event. The whole
/// batch is rejected if any event is invalid; 202 is only returned after every
/// publish is confirmed.
/// </summary>
public sealed partial class IngestService(IEventPublisher publisher, IClock clock)
{
    public const int MaxEventsPerBatch = 500;

    public async Task<int> IngestAsync(
        Guid tenantId, IReadOnlyList<IngestEventDto>? events, string correlationId, CancellationToken ct)
    {
        if (events is null || events.Count == 0)
        {
            throw AppException.Validation("A batch must contain between 1 and 500 events.", "events");
        }

        if (events.Count > MaxEventsPerBatch)
        {
            throw AppException.Validation($"A batch can contain at most {MaxEventsPerBatch} events.", "events");
        }

        var now = clock.UtcNow;
        var seen = new HashSet<Guid>();
        var messages = new List<EventMessage>(events.Count);

        for (var index = 0; index < events.Count; index++)
        {
            var evt = events[index];
            var field = $"events[{index}]";

            if (evt.EventId == Guid.Empty)
            {
                throw AppException.Validation($"{field}.eventId must be a UUID.", $"{field}.eventId");
            }

            if (!seen.Add(evt.EventId))
            {
                throw AppException.Validation($"{field}.eventId appears twice in the batch.", $"{field}.eventId");
            }

            if (!Enum.TryParse<AdEventType>(evt.Type, true, out var type))
            {
                throw AppException.Validation($"{field}.type must be impression, click or conversion.", $"{field}.type");
            }

            if (evt.AdvertiserId == Guid.Empty)
            {
                throw AppException.Validation($"{field}.advertiserId is required.", $"{field}.advertiserId");
            }

            if (type is AdEventType.Impression or AdEventType.Click)
            {
                if (evt.CampaignId is null || evt.CampaignId == Guid.Empty)
                {
                    throw AppException.Validation($"{field}.campaignId is required for {type}.", $"{field}.campaignId");
                }

                if (evt.Revenue is > 0)
                {
                    throw AppException.Validation($"{field}.revenue only applies to conversions.", $"{field}.revenue");
                }
            }
            else
            {
                if (evt.CampaignId is not null)
                {
                    throw AppException.Validation(
                        $"{field}.campaignId must be omitted for a conversion.", $"{field}.campaignId");
                }

                if (evt.Revenue is null or < 0)
                {
                    throw AppException.Validation(
                        $"{field}.revenue is required and cannot be negative.", $"{field}.revenue");
                }

                if (decimal.Round(evt.Revenue.Value, 2) != evt.Revenue.Value)
                {
                    throw AppException.Validation($"{field}.revenue allows at most two decimals.", $"{field}.revenue");
                }
            }

            if (string.IsNullOrWhiteSpace(evt.UserRef) || !UserRefPattern().IsMatch(evt.UserRef))
            {
                throw AppException.Validation(
                    $"{field}.userRef must be 1 to 64 synthetic characters (letters, digits, . _ -).",
                    $"{field}.userRef");
            }

            if (evt.OccurredAt > now.AddMinutes(5))
            {
                throw AppException.Validation(
                    $"{field}.occurredAt cannot be more than five minutes in the future.", $"{field}.occurredAt");
            }

            var revenue = type == AdEventType.Conversion ? evt.Revenue!.Value : 0m;
            var occurredAt = evt.OccurredAt.Kind == DateTimeKind.Utc
                ? evt.OccurredAt
                : evt.OccurredAt.ToUniversalTime();

            var hash = Hash(evt.EventId, type, evt.AdvertiserId, evt.CampaignId, evt.UserRef, revenue, occurredAt);
            var payload = Json.Serialize(new
            {
                eventId = evt.EventId,
                type = type.ToString(),
                advertiserId = evt.AdvertiserId,
                campaignId = evt.CampaignId,
                userRef = evt.UserRef,
                revenue,
                occurredAt,
            });

            messages.Add(new EventMessage(
                tenantId, evt.EventId, type, evt.AdvertiserId, evt.CampaignId, evt.UserRef,
                revenue, occurredAt, payload, hash, correlationId));
        }

        await publisher.PublishAsync(messages, ct);
        return messages.Count;
    }

    public static string Hash(
        Guid eventId, AdEventType type, Guid advertiserId, Guid? campaignId,
        string userRef, decimal revenue, DateTime occurredAt)
    {
        var canonical =
            $"{eventId:N}|{type}|{advertiserId:N}|{campaignId?.ToString("N") ?? "-"}|{userRef}|{revenue:0.00}|{occurredAt:O}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex UserRefPattern();
}
