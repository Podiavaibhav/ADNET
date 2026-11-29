using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Domain;
using AdPilot.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AdPilot.Api.Security;

/// <summary>
/// Resolves the tenant from an X-Api-Key header. The raw key is hashed before
/// lookup and never logged; a revoked key is indistinguishable from an unknown one.
/// </summary>
public sealed class ApiKeyAuthenticator(IAdPilotDbContext db, ITenantScope scope)
{
    public const string Header = "X-Api-Key";

    public async Task<ApiKey> RequireAsync(HttpContext context, CancellationToken ct)
    {
        var raw = context.Request.Headers[Header].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw AppException.Unauthorized("X-Api-Key header is required.");
        }

        var hash = ApiKeyGenerator.Hash(raw);
        var key = await db.ApiKeys.AsNoTracking()
            .FirstOrDefaultAsync(k => k.KeyHash == hash, ct);
        if (key is null || key.RevokedAt is not null)
        {
            throw AppException.Unauthorized("API key is invalid or revoked.");
        }

        scope.Set(key.TenantId, null, "ApiKey", null);
        return key;
    }

    public static string PartitionKey(HttpContext context)
    {
        var raw = context.Request.Headers[Header].FirstOrDefault();
        return string.IsNullOrWhiteSpace(raw) ? "missing-key" : ApiKeyGenerator.Hash(raw);
    }
}
