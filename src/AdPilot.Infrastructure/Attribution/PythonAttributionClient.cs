using System.Diagnostics;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Settings;
using AdPilot.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AdPilot.Infrastructure.Attribution;

/// <summary>
/// Calls the internal Python service over HTTP. The service token travels in a
/// header, the port is never published, and a failed or invalid response means
/// the run fails without replacing existing credits.
/// </summary>
public sealed class PythonAttributionClient(
    HttpClient http,
    IOptions<PythonOptions> options,
    ILogger<PythonAttributionClient> logger,
    IHttpContextAccessor httpContext) : IAttributionClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<IReadOnlyList<AttributionCreditResult>> AttributeAsync(
        IReadOnlyList<AttributionConversionInput> conversions, CancellationToken ct)
    {
        var request = new
        {
            conversions = conversions.Select(c => new
            {
                conversionId = c.ConversionId,
                revenue = c.Revenue.ToString("0.00", CultureInfo.InvariantCulture),
                touches = c.Touches.Select(t => new
                {
                    touchId = t.TouchId,
                    campaignId = t.CampaignId,
                    occurredAt = t.OccurredAt.ToString("O", CultureInfo.InvariantCulture),
                }),
            }),
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, "/attribute")
        {
            Content = JsonContent.Create(request, options: Json),
        };
        message.Headers.Add("X-Internal-Token", options.Value.Token);

        var correlationId = httpContext.HttpContext?.TraceIdentifier
            ?? Activity.Current?.Id
            ?? Guid.NewGuid().ToString("N");
        message.Headers.Add("X-Correlation-ID", correlationId);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError("Attribution service unreachable: {ErrorType}", ex.GetType().Name);
            throw new AppException(HttpStatusCode.ServiceUnavailable, "Attribution service unreachable");
        }

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("Attribution service returned {StatusCode}", (int)response.StatusCode);
            throw new AppException(
                HttpStatusCode.BadGateway,
                "Attribution service failed",
                $"The service returned {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<PythonResponse>(Json, ct)
            ?? throw new AppException(HttpStatusCode.BadGateway, "Attribution service returned no body");

        var results = new List<AttributionCreditResult>();
        foreach (var conversion in body.Results ?? [])
        {
            foreach (var credit in conversion.Credits ?? [])
            {
                if (!EnumText.TryParseModel(credit.Model, out var model))
                {
                    throw new AppException(HttpStatusCode.BadGateway, "Attribution service returned an unknown model");
                }

                results.Add(new AttributionCreditResult(
                    conversion.ConversionId, model, credit.TouchId, credit.CampaignId,
                    credit.Fraction, credit.Revenue));
            }
        }

        return results;
    }

    private sealed record PythonResponse(List<PythonConversion>? Results);

    private sealed record PythonConversion(Guid ConversionId, List<PythonCredit>? Credits);

    private sealed record PythonCredit(
        string? Model,
        Guid TouchId,
        Guid CampaignId,
        decimal Fraction,
        decimal Revenue);
}
