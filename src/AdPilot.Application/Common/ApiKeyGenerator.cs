using System.Security.Cryptography;
using System.Text;

namespace AdPilot.Application.Common;

/// <summary>
/// API keys follow <c>adp_&lt;prefix&gt;_&lt;secret&gt;</c>. Only the prefix and a
/// SHA-256 hash are stored; the raw key is returned once at creation.
/// </summary>
public static class ApiKeyGenerator
{
    public const string PrefixMarker = "adp_";

    public static (string RawKey, string Prefix, string Hash) Create()
    {
        var body = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var prefix = body[..8];
        var raw = $"{PrefixMarker}{prefix}_{body[8..]}";
        return (raw, prefix, Hash(raw));
    }

    public static string Hash(string rawKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey)));
}
