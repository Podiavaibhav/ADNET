using AdPilot.Application.Common;
using AdPilot.Application.Settings;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;

namespace AdPilot.Api.Security;

/// <summary>
/// Login attempts per minute per IP and email, in memory because there is one API
/// instance. The built-in limiter also caps attempts per IP, so a password spray
/// across many emails still meets a ceiling. The limit is configuration so tests
/// can raise it without weakening production defaults.
/// </summary>
public sealed class LoginRateLimiter(IOptions<RateLimitOptions> options)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, ConcurrentQueue<DateTime>> _attempts = new();
    private long _calls;

    private int PermitLimit => Math.Max(1, options.Value.LoginPerMinutePerIpAndEmail);

    public void Check(string? ip, string email)
    {
        var key = $"{ip ?? "unknown"}|{email.Trim().ToLowerInvariant()}";
        var queue = _attempts.GetOrAdd(key, _ => new ConcurrentQueue<DateTime>());
        var now = DateTime.UtcNow;

        while (queue.TryPeek(out var oldest) && now - oldest > Window)
        {
            queue.TryDequeue(out _);
        }

        if (queue.Count >= PermitLimit)
        {
            throw AppException.TooManyRequests("Too many login attempts. Try again in a minute.");
        }

        queue.Enqueue(now);

        // Opportunistic sweep keeps the dictionary from growing without a timer.
        if (Interlocked.Increment(ref _calls) % 500 == 0)
        {
            foreach (var stale in _attempts.Where(pair => pair.Value.IsEmpty
                         || (pair.Value.TryPeek(out var first) && now - first > Window * 2)))
            {
                _attempts.TryRemove(stale.Key, out _);
            }
        }
    }
}
