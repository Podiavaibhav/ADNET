using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

public sealed class SpendService(IAdPilotDbContext db, ITenantScope scope, IClock clock, AuditWriter audit)
{
    private const int MaxDeadlockRetries = 3;

    public async Task<PagedResult<SpendEntryDto>> ListAsync(
        Guid campaignId, int page, int pageSize, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        await access.RequireCampaignAsync(db, campaignId, ct);
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var query = db.SpendEntries
            .Where(s => s.TenantId == access.TenantId && s.CampaignId == campaignId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(s => s.OccurredAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        return new PagedResult<SpendEntryDto>(
            rows.Select(s => new SpendEntryDto(s.Id, s.Amount, s.OccurredAt, s.IdempotencyKey)).ToList(),
            page, pageSize, total);
    }

    public async Task<RecordSpendResponse> RecordAsync(
        Guid campaignId, decimal amount, string idempotencyKey, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireWriteCampaigns();

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 128)
        {
            throw AppException.Validation("Idempotency-Key header is required (max 128 characters).");
        }

        var spendError = CampaignRules.ValidateSpend(amount);
        if (spendError is not null)
        {
            throw AppException.Validation(spendError, "amount");
        }

        var amountRounded = decimal.Round(amount, 2);
        var requestHash = Hash(campaignId, amountRounded);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // EnableRetryOnFailure forbids raw user transactions: the whole
                // transaction runs inside the DbContext execution strategy.
                var strategy = db.Database.CreateExecutionStrategy();
                return await strategy.ExecuteAsync(() =>
                    RecordOnceAsync(access, campaignId, amountRounded, idempotencyKey, requestHash, ct));
            }
            catch (Exception ex) when (attempt < MaxDeadlockRetries && IsDeadlock(ex))
            {
                // Restart the whole transaction; the key and the ledger make it safe.
                await Task.Delay(25 * attempt, ct);
            }
        }
    }

    private async Task<RecordSpendResponse> RecordOnceAsync(
        AccessScope access, Guid campaignId, decimal amount, string key, string requestHash,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The lock serialises concurrent requests for the same campaign, so the
        // budget check and the update cannot interleave.
        var campaign = await db.Campaigns
            .FromSqlInterpolated($"""
                SELECT * FROM [Campaigns] WITH (UPDLOCK, ROWLOCK)
                WHERE [TenantId] = {access.TenantId} AND [Id] = {campaignId}
                """)
            .FirstOrDefaultAsync(ct)
            ?? throw AppException.NotFound("Campaign");

        if (access.ViewerAdvertiserId is { } own && own != campaign.AdvertiserId)
        {
            throw AppException.NotFound("Campaign");
        }

        var existing = await db.SpendEntries
            .FirstOrDefaultAsync(s => s.TenantId == access.TenantId && s.IdempotencyKey == key, ct);

        if (existing is not null)
        {
            if (existing.RequestHash != requestHash || existing.CampaignId != campaignId)
            {
                throw AppException.Unprocessable(
                    "That Idempotency-Key was already used for a different spend request.",
                    "idempotencyKey");
            }

            await transaction.CommitAsync(ct);
            return new RecordSpendResponse(
                existing.Id, existing.Amount, campaign.Spent, campaign.Budget, existing.OccurredAt, Replayed: true);
        }

        if (campaign.Status != CampaignStatus.Active)
        {
            throw AppException.Conflict("Spend can only be recorded on an active campaign.");
        }

        if (campaign.Spent + amount > campaign.Budget)
        {
            throw AppException.Conflict(
                $"Spend of {amount:0.00} would exceed the remaining budget of {campaign.Remaining:0.00}.",
                "amount");
        }

        var now = clock.UtcNow;
        var entry = new SpendEntry
        {
            Id = Guid.NewGuid(),
            TenantId = access.TenantId,
            CampaignId = campaign.Id,
            Amount = amount,
            OccurredAt = now,
            IdempotencyKey = key,
            RequestHash = requestHash,
            ActorId = access.UserId == Guid.Empty ? null : access.UserId,
        };

        var before = new { campaign.Spent, campaign.Budget };
        campaign.Spent += amount;
        db.SpendEntries.Add(entry);
        audit.Add("spend.recorded", "Campaign", campaign.Id.ToString(), before,
            new { campaign.Spent, campaign.Budget, Amount = amount, EntryId = entry.Id });

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Another request inserted the same key first: return its result.
            await transaction.RollbackAsync(ct);
            var winner = await db.SpendEntries.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == access.TenantId && s.IdempotencyKey == key, ct)
                ?? throw AppException.Conflict("Concurrent spend request could not be resolved.");

            if (winner.RequestHash != requestHash)
            {
                throw AppException.Unprocessable(
                    "That Idempotency-Key was already used for a different spend request.",
                    "idempotencyKey");
            }

            return new RecordSpendResponse(
                winner.Id, winner.Amount, campaign.Spent, campaign.Budget, winner.OccurredAt, Replayed: true);
        }

        return new RecordSpendResponse(
            entry.Id, entry.Amount, campaign.Spent, campaign.Budget, entry.OccurredAt, Replayed: false);
    }

    private static string Hash(Guid campaignId, decimal amount) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{campaignId:N}:{amount:0.00}")));

    private static bool IsDeadlock(Exception ex) =>
        ex is SqlException { Number: 1205 }
        || (ex.InnerException is SqlException { Number: 1205 });

    private static bool IsUniqueViolation(Exception ex) =>
        ex is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } }
        || ex is SqlException { Number: 2601 or 2627 };
}
