using Serilog.Context;
using System.Text.RegularExpressions;

namespace AdPilot.Api.Middleware;

/// <summary>
/// Accepts a well-formed client correlation id or generates one, echoes it and
/// pushes it into the log context so every line and every published message can
/// be traced end to end.
/// </summary>
public sealed partial class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string Header = "X-Correlation-ID";
    public const string ItemKey = "CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[Header].FirstOrDefault();
        var correlationId = incoming is not null && IsValid(incoming)
            ? incoming
            : Guid.NewGuid().ToString("N");

        context.TraceIdentifier = correlationId;
        context.Items[ItemKey] = correlationId;
        context.Response.Headers[Header] = correlationId;

        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            await next(context);
        }
    }

    public static string Get(HttpContext context) =>
        context.Items[ItemKey] as string ?? context.TraceIdentifier;

    private static bool IsValid(string value) =>
        value.Length is > 0 and <= 64 && ValidPattern().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidPattern();
}
