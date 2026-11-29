using AdPilot.Application.Abstractions;
using AdPilot.Application.Settings;
using AdPilot.Domain;
using AdPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AdPilot.Infrastructure.Messaging;

public enum ProcessOutcomeKind
{
    Processed,
    Duplicate,
    PermanentFailure,
    TransientFailure,
}

public sealed record ProcessOutcome(ProcessOutcomeKind Kind, string? Reason = null, int Attempts = 0);

public sealed class TransientEventException(string message) : Exception(message);

/// <summary>
/// The worker side of event processing: ownership, deduplication and the daily
/// totals all happen in one transaction, and a message is only acknowledged
/// after that transaction commits.
/// </summary>
public sealed class EventProcessor(
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    IOptions<ObservabilityOptions> observability,
    ILogger<EventProcessor> logger)
{
    public async Task<ProcessOutcome> ProcessAsync(EventMessage message, int attempt, CancellationToken ct)
    {
        var fault = observability.Value.FaultEventId;
        if (environment.IsDevelopment()
            && !string.IsNullOrWhiteSpace(fault)
            && Guid.TryParse(fault, out var faultId)
            && faultId == message.EventId)
        {
            // Development-only fault switch used by the tracing proof.
            throw new TransientEventException("Injected fault for event " + message.EventId);
        }

        await using var scope = scopes.CreateAsyncScope();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantScope>();
        tenantScope.Set(message.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<AdPilotDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<IClock>();

        var advertiser = await db.Advertisers.AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == message.TenantId && a.Id == message.AdvertiserId, ct);
        if (advertiser is null)
        {
            return new ProcessOutcome(ProcessOutcomeKind.PermanentFailure, "Advertiser is not owned by this tenant.");
        }

        if (message.Type == AdEventType.Conversion && message.CampaignId is not null)
        {
            return new ProcessOutcome(ProcessOutcomeKind.PermanentFailure, "Conversion event must not carry a campaign.");
        }

        if (message.CampaignId is { } campaignId)
        {
            var campaignOwned = await db.Campaigns.AsNoTracking()
                .AnyAsync(c => c.TenantId == message.TenantId && c.Id == campaignId
                               && c.AdvertiserId == message.AdvertiserId, ct);
            if (!campaignOwned)
            {
                return new ProcessOutcome(ProcessOutcomeKind.PermanentFailure,
                    "Campaign does not belong to the advertiser.");
            }
        }

        var existing = await db.AdEvents.AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == message.TenantId && e.EventId == message.EventId, ct);
        if (existing is not null)
        {
            return existing.PayloadHash == message.PayloadHash
                ? new ProcessOutcome(ProcessOutcomeKind.Duplicate)
                : new ProcessOutcome(ProcessOutcomeKind.PermanentFailure,
                    "Event ID was reused with a different payload.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.AdEvents.Add(new AdEvent
            {
                Id = Guid.NewGuid(),
                TenantId = message.TenantId,
                EventId = message.EventId,
                Type = message.Type,
                AdvertiserId = message.AdvertiserId,
                CampaignId = message.CampaignId,
                UserRef = message.UserRef,
                Revenue = message.Revenue,
                OccurredAt = message.OccurredAt,
                ReceivedAt = clock.UtcNow,
                PayloadHash = message.PayloadHash,
            });

            if (message.Type != AdEventType.Conversion && message.CampaignId is { } id)
            {
                var date = DateOnly.FromDateTime(message.OccurredAt);
                var impressions = message.Type == AdEventType.Impression ? 1 : 0;
                var clicks = message.Type == AdEventType.Click ? 1 : 0;

                // HOLDLOCK + UPDLOCK serialises the upsert so concurrent messages
                // for the same campaign and day cannot lose an increment.
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    IF EXISTS (SELECT 1 FROM dbo.[DailyCampaignStats] WITH (UPDLOCK, HOLDLOCK)
                               WHERE [TenantId] = {message.TenantId} AND [CampaignId] = {id} AND [Date] = {date})
                    BEGIN
                        UPDATE dbo.[DailyCampaignStats]
                        SET [Impressions] = [Impressions] + {impressions},
                            [Clicks] = [Clicks] + {clicks}
                        WHERE [TenantId] = {message.TenantId} AND [CampaignId] = {id} AND [Date] = {date};
                    END
                    ELSE
                    BEGIN
                        INSERT INTO dbo.[DailyCampaignStats] ([TenantId], [CampaignId], [Date], [Impressions], [Clicks])
                        VALUES ({message.TenantId}, {id}, {date}, {impressions}, {clicks});
                    END
                    """, ct);
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new ProcessOutcome(ProcessOutcomeKind.Processed);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            // Another delivery inserted the same event first.
            await transaction.RollbackAsync(ct);
            var winner = await db.AdEvents.AsNoTracking()
                .FirstOrDefaultAsync(e => e.TenantId == message.TenantId && e.EventId == message.EventId, ct);
            return winner is not null && winner.PayloadHash == message.PayloadHash
                ? new ProcessOutcome(ProcessOutcomeKind.Duplicate)
                : new ProcessOutcome(ProcessOutcomeKind.PermanentFailure,
                    "Event ID was reused with a different payload.");
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 1205 or -2 or 4060 or 40197 or 40501 or 49918)
        {
            logger.LogWarning("Transient database error for event {EventId}: {Number}", message.EventId, ex.Number);
            throw new TransientEventException("Database is temporarily unavailable.");
        }
    }
}
