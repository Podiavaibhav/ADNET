using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

/// <summary>
/// Writes audit rows in the same unit of work as the change they describe.
/// Callers never save after auditing; one SaveChanges commits both or neither.
/// Values passed in must already be safe (no hashes, tokens or passwords).
/// </summary>
public sealed class AuditWriter(IAdPilotDbContext db, IClock clock, ITenantScope scope)
{
    public void Add(string action, string entity, string entityId, object? before, object? after)
    {
        var tenantId = scope.TenantId ?? throw AppException.Unauthorized();
        var changes = new Dictionary<string, object?>();
        if (before is not null)
        {
            changes["before"] = before;
        }

        if (after is not null)
        {
            changes["after"] = after;
        }

        db.AuditLogs.Add(new AuditLog
        {
            TenantId = tenantId,
            ActorId = scope.UserId,
            Action = action,
            Entity = entity,
            EntityId = entityId,
            Changes = Json.Serialize(changes),
            At = clock.UtcNow,
        });
    }
}

public sealed class AuditQueryService(IAdPilotDbContext db, ITenantScope scope)
{
    public async Task<PagedResult<Dtos.AuditLogDto>> ListAsync(
        int page, int pageSize, string? entity, string? action, Guid? actorId,
        DateTime? from, DateTime? to, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Viewing the audit log");

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var query = db.AuditLogs.AsNoTracking().Where(a => a.TenantId == access.TenantId);

        if (!string.IsNullOrWhiteSpace(entity))
        {
            query = query.Where(a => a.Entity == entity);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(a => a.Action == action);
        }

        if (actorId is { } actor)
        {
            query = query.Where(a => a.ActorId == actor);
        }

        if (from is { } f)
        {
            query = query.Where(a => a.At >= f);
        }

        if (to is { } t)
        {
            query = query.Where(a => a.At <= t);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var actorIds = rows.Where(r => r.ActorId is not null).Select(r => r.ActorId!.Value).Distinct().ToList();
        var emails = await db.Users.AsNoTracking()
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email, ct);

        return new PagedResult<Dtos.AuditLogDto>(
            rows.Select(r => new Dtos.AuditLogDto(
                r.Id, r.At, r.ActorId,
                r.ActorId is { } id && emails.TryGetValue(id, out var email) ? email : null,
                r.Action, r.Entity, r.EntityId, r.Changes)).ToList(),
            page, pageSize, total);
    }
}
