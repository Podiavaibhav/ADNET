using System.Globalization;
using System.Text.Json;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

public sealed class FailedEventService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock,
    IEventPublisher publisher)
{
    public async Task<PagedResult<FailedEventDto>> ListAsync(
        int page, int pageSize, string? status, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var query = db.FailedEvents.AsNoTracking().Where(f => f.TenantId == access.TenantId);
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<FailedEventStatus>(status, true, out var parsed))
        {
            query = query.Where(f => f.Status == parsed);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(f => f.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        return new PagedResult<FailedEventDto>(
            rows.Select(f => new FailedEventDto(
                f.Id, f.EventId, f.Reason, f.Attempts, f.Status.ToString(), f.CreatedAt, SafePayload(f.Payload))).ToList(),
            page, pageSize, total);
    }

    /// <summary>
    /// Requeues the original event with the same event id and the original
    /// correlation id. Deduplication makes a repeat safe.
    /// </summary>
    public async Task RetryAsync(Guid id, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();

        var failed = await db.FailedEvents
            .FirstOrDefaultAsync(f => f.Id == id && f.TenantId == access.TenantId, ct)
            ?? throw AppException.NotFound("Failed event");

        var message = Rebuild(failed);
        await publisher.PublishAsync([message], ct);

        failed.Status = FailedEventStatus.Retried;
        failed.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private static EventMessage Rebuild(FailedEvent failed)
    {
        try
        {
            using var document = JsonDocument.Parse(failed.Payload);
            var root = document.RootElement;
            var eventId = root.GetProperty("eventId").GetGuid();
            var type = Enum.Parse<AdEventType>(root.GetProperty("type").GetString()!, true);
            var advertiserId = root.GetProperty("advertiserId").GetGuid();
            Guid? campaignId = root.TryGetProperty("campaignId", out var campaign)
                               && campaign.ValueKind == JsonValueKind.String
                ? campaign.GetGuid()
                : null;
            var userRef = root.GetProperty("userRef").GetString() ?? string.Empty;
            var revenue = ParseRevenue(root.TryGetProperty("revenue", out var money) ? money : default);
            var occurredAt = root.GetProperty("occurredAt").GetDateTime().ToUniversalTime();
            var payload = root.GetRawText();
            var hash = IngestService.Hash(eventId, type, advertiserId, campaignId, userRef, revenue, occurredAt);
            return new EventMessage(
                failed.TenantId, eventId, type, advertiserId, campaignId, userRef, revenue,
                occurredAt, payload, hash, failed.CorrelationId);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException)
        {
            throw AppException.Conflict("The stored payload cannot be requeued.");
        }
    }

    private static decimal ParseRevenue(JsonElement money)
    {
        return money.ValueKind switch
        {
            JsonValueKind.Number => money.GetDecimal(),
            JsonValueKind.String => decimal.Parse(money.GetString()!, CultureInfo.InvariantCulture),
            JsonValueKind.Null => 0m,
            _ => 0m,
        };
    }

    /// <summary>Payloads are echoed without userRef so the UI shows safe details only.</summary>
    private static string SafePayload(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            return Json.Serialize(new
            {
                eventId = root.TryGetProperty("eventId", out var id) ? id.ToString() : "",
                type = root.TryGetProperty("type", out var type) ? type.ToString() : "",
                occurredAt = root.TryGetProperty("occurredAt", out var at) ? at.ToString() : "",
                revenue = root.TryGetProperty("revenue", out var revenue) ? revenue.ToString() : "",
            });
        }
        catch (JsonException)
        {
            return "{}";
        }
    }
}
