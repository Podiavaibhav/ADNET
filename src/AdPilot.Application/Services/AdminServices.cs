using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Application.Services;

public sealed class UserAdminService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock,
    IPasswordService passwords,
    AuditWriter audit)
{
    public async Task<PagedResult<UserDto>> ListAsync(
        int page, int pageSize, string? search, string? role, bool? isActive, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Listing users");
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var query = db.Users.AsNoTracking().Where(u => u.TenantId == access.TenantId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(u => u.Email.Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(u => u.Role == role);
        }

        if (isActive is { } active)
        {
            query = query.Where(u => u.IsActive == active);
        }

        var total = await query.CountAsync(ct);
        var users = await query.OrderBy(u => u.Email)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var advertiserIds = users.Where(u => u.AdvertiserId is not null)
            .Select(u => u.AdvertiserId!.Value).Distinct().ToList();
        var names = await db.Advertisers.AsNoTracking()
            .Where(a => advertiserIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        return new PagedResult<UserDto>(
            users.Select(u => ToDto(u, u.AdvertiserId is { } id && names.TryGetValue(id, out var n) ? n : null)).ToList(),
            page, pageSize, total);
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Creating users");

        if (!AdPilot.Domain.Roles.IsValid(request.Role))
        {
            throw AppException.Validation("Role must be AgencyAdmin, CampaignManager or AdvertiserViewer.", "role");
        }

        if (request.Password.Length < 12)
        {
            throw AppException.Validation("Password must be at least 12 characters.", "password");
        }

        var normalized = AuthService.Normalize(request.Email);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct))
        {
            throw AppException.Conflict("An account with that email already exists.");
        }

        Guid? advertiserId = null;
        if (request.Role == AdPilot.Domain.Roles.AdvertiserViewer)
        {
            advertiserId = request.AdvertiserId
                ?? throw AppException.Validation("A viewer must be linked to one advertiser.", "advertiserId");
            await access.RequireAdvertiserAsync(db, advertiserId.Value, ct);
        }
        else if (request.AdvertiserId is not null)
        {
            throw AppException.Validation("Only a viewer can be linked to an advertiser.", "advertiserId");
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            TenantId = access.TenantId,
            AdvertiserId = advertiserId,
            Email = request.Email.Trim(),
            NormalizedEmail = normalized,
            PasswordHash = passwords.Hash(request.Password),
            Role = request.Role,
            IsActive = true,
            CreatedAt = clock.UtcNow,
        };
        db.Users.Add(user);
        audit.Add("user.created", "User", user.Id.ToString(),
            null, new { user.Email, user.Role, user.AdvertiserId, user.IsActive });
        await db.SaveChangesAsync(ct);
        return ToDto(user, null);
    }

    public async Task<UserDto> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Editing users");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.TenantId == access.TenantId, ct)
            ?? throw AppException.NotFound("User");

        var before = new { user.Email, user.Role, user.AdvertiserId, user.IsActive };

        if (request.Role is not null)
        {
            if (!AdPilot.Domain.Roles.IsValid(request.Role))
            {
                throw AppException.Validation("Unknown role.", "role");
            }

            user.Role = request.Role;
        }

        if (request.IsActive is { } active)
        {
            if (!active && user.Id == access.UserId)
            {
                throw AppException.Conflict("You cannot deactivate your own account.");
            }

            user.IsActive = active;
        }

        if (request.ClearAdvertiser || request.AdvertiserId is not null)
        {
            if (request.AdvertiserId is { } advertiserId)
            {
                await access.RequireAdvertiserAsync(db, advertiserId, ct);
                user.AdvertiserId = advertiserId;
            }
            else
            {
                user.AdvertiserId = null;
            }
        }

        if (user.Role == AdPilot.Domain.Roles.AdvertiserViewer && user.AdvertiserId is null)
        {
            throw AppException.Validation("A viewer must be linked to one advertiser.", "advertiserId");
        }

        if (user.Role != AdPilot.Domain.Roles.AdvertiserViewer && user.AdvertiserId is not null)
        {
            user.AdvertiserId = null;
        }

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            if (request.Password.Length < 12)
            {
                throw AppException.Validation("Password must be at least 12 characters.", "password");
            }

            user.PasswordHash = passwords.Hash(request.Password);
        }

        audit.Add("user.updated", "User", user.Id.ToString(), before,
            new { user.Email, user.Role, user.AdvertiserId, user.IsActive });
        await db.SaveChangesAsync(ct);
        return ToDto(user, null);
    }

    private static UserDto ToDto(User u, string? advertiserName) =>
        new(u.Id, u.Email, u.Role, u.IsActive, u.AdvertiserId, advertiserName, u.CreatedAt);
}

public sealed class ApiKeyService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock,
    AuditWriter audit)
{
    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Listing API keys");
        var keys = await db.ApiKeys.AsNoTracking()
            .Where(k => k.TenantId == access.TenantId)
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(ct);
        return keys.Select(k => new ApiKeyDto(k.Id, k.Prefix, k.CreatedAt, k.RevokedAt, k.RevokedAt is null)).ToList();
    }

    public async Task<CreatedApiKeyDto> CreateAsync(CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Creating API keys");

        var (raw, prefix, hash) = ApiKeyGenerator.Create();
        // The prefix is unique: retry in the vanishingly unlikely collision case.
        while (await db.ApiKeys.AnyAsync(k => k.Prefix == prefix, ct))
        {
            (raw, prefix, hash) = ApiKeyGenerator.Create();
        }

        var key = new ApiKey
        {
            Id = Guid.NewGuid(),
            TenantId = access.TenantId,
            Prefix = prefix,
            KeyHash = hash,
            CreatedAt = clock.UtcNow,
        };
        db.ApiKeys.Add(key);
        audit.Add("apikey.created", "ApiKey", key.Id.ToString(), null, new { key.Prefix });
        await db.SaveChangesAsync(ct);
        return new CreatedApiKeyDto(key.Id, key.Prefix, raw, key.CreatedAt);
    }

    public async Task RevokeAsync(Guid id, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Revoking API keys");
        var key = await db.ApiKeys.FirstOrDefaultAsync(k => k.Id == id && k.TenantId == access.TenantId, ct)
            ?? throw AppException.NotFound("API key");
        if (key.RevokedAt is null)
        {
            key.RevokedAt = clock.UtcNow;
            audit.Add("apikey.revoked", "ApiKey", key.Id.ToString(), new { key.Prefix }, new { key.RevokedAt });
            await db.SaveChangesAsync(ct);
        }
    }
}

public sealed class AdvertiserService(
    IAdPilotDbContext db,
    ITenantScope scope,
    IClock clock,
    AuditWriter audit)
{
    public async Task<IReadOnlyList<AdvertiserDto>> ListAsync(
        string? search, bool includeInactive, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        var query = access.Advertisers(db);
        if (!includeInactive)
        {
            query = query.Where(a => a.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(a => a.Name.Contains(term));
        }

        var rows = await query.OrderBy(a => a.Name).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await db.Campaigns.AsNoTracking()
            .Where(c => ids.Contains(c.AdvertiserId))
            .GroupBy(c => c.AdvertiserId)
            .Select(g => new { AdvertiserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AdvertiserId, x => x.Count, ct);

        return rows.Select(a => new AdvertiserDto(
            a.Id, a.Name, a.IsActive, a.CreatedAt,
            counts.TryGetValue(a.Id, out var count) ? count : 0)).ToList();
    }

    public async Task<AdvertiserDto> CreateAsync(AdvertiserRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Creating advertisers");

        var nameError = CampaignRules.ValidateName(request.Name);
        if (nameError is not null)
        {
            throw AppException.Validation(nameError, "name");
        }

        var name = request.Name.Trim();
        if (await db.Advertisers.AnyAsync(a => a.TenantId == access.TenantId && a.Name == name, ct))
        {
            throw AppException.Conflict("An advertiser with that name already exists.");
        }

        var advertiser = new Advertiser
        {
            Id = Guid.NewGuid(),
            TenantId = access.TenantId,
            Name = name,
            IsActive = request.IsActive,
            CreatedAt = clock.UtcNow,
        };
        db.Advertisers.Add(advertiser);
        audit.Add("advertiser.created", "Advertiser", advertiser.Id.ToString(), null,
            new { advertiser.Name, advertiser.IsActive });
        await db.SaveChangesAsync(ct);
        return new AdvertiserDto(advertiser.Id, advertiser.Name, advertiser.IsActive, advertiser.CreatedAt, 0);
    }

    public async Task<AdvertiserDto> UpdateAsync(Guid id, AdvertiserRequest request, CancellationToken ct)
    {
        var access = AccessScope.From(scope);
        access.RequireAdmin("Editing advertisers");

        var advertiser = await db.Advertisers
            .FirstOrDefaultAsync(a => a.Id == id && a.TenantId == access.TenantId, ct)
            ?? throw AppException.NotFound("Advertiser");

        var nameError = CampaignRules.ValidateName(request.Name);
        if (nameError is not null)
        {
            throw AppException.Validation(nameError, "name");
        }

        var name = request.Name.Trim();
        if (await db.Advertisers.AnyAsync(
                a => a.TenantId == access.TenantId && a.Id != id && a.Name == name, ct))
        {
            throw AppException.Conflict("An advertiser with that name already exists.");
        }

        var before = new { advertiser.Name, advertiser.IsActive };
        advertiser.Name = name;
        advertiser.IsActive = request.IsActive;
        audit.Add("advertiser.updated", "Advertiser", advertiser.Id.ToString(), before,
            new { advertiser.Name, advertiser.IsActive });
        await db.SaveChangesAsync(ct);

        var count = await db.Campaigns.CountAsync(c => c.AdvertiserId == id, ct);
        return new AdvertiserDto(advertiser.Id, advertiser.Name, advertiser.IsActive, advertiser.CreatedAt, count);
    }
}
