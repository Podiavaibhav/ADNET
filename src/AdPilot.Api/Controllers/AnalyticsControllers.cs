using AdPilot.Api.Middleware;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Application.Services;
using AdPilot.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AdPilot.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1")]
public sealed class AnalyticsController(
    AnalyticsService analytics,
    AttributionService attribution) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<DashboardResponse>> Dashboard(
        [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        [FromQuery] Guid? advertiserId = null, [FromQuery] string? channel = null,
        [FromQuery] string? model = null, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? today;
        var start = from ?? end.AddDays(-29);
        var parsedChannel = EnumText.TryParseChannel(channel, out var channelValue) ? channelValue : (Channel?)null;
        var parsedModel = EnumText.TryParseModel(model, out var modelValue) ? modelValue : AttributionModel.LastTouch;
        return Ok(await analytics.GetDashboardAsync(
            new DashboardRequest(start, end, advertiserId, parsedChannel, parsedModel), ct));
    }

    [HttpPost("attribution/runs")]
    public async Task<ActionResult<AttributionRunDto>> Run(
        AttributionRunRequest request, CancellationToken ct)
    {
        var run = await attribution.RunAsync(request, ct);
        return StatusCode(StatusCodes.Status202Accepted, run);
    }

    [HttpGet("attribution/results")]
    public async Task<ActionResult<AttributionResultDto>> Results(
        [FromQuery] Guid advertiserId, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? today;
        var start = from ?? end.AddDays(-29);
        return Ok(await attribution.ResultsAsync(advertiserId, start, end, ct));
    }

    [HttpGet("attribution/conversions")]
    public async Task<ActionResult<IReadOnlyList<ConversionListItem>>> Conversions(
        [FromQuery] Guid advertiserId, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        [FromQuery] string? model = null, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? today;
        var start = from ?? end.AddDays(-29);
        var parsed = EnumText.TryParseModel(model, out var value) ? value : AttributionModel.LastTouch;
        return Ok(await attribution.ConversionsAsync(advertiserId, start, end, parsed, ct));
    }

    [HttpGet("attribution/journey/{conversionId:guid}")]
    public async Task<ActionResult<JourneyDto>> Journey(
        Guid conversionId, [FromQuery] string? model = null, CancellationToken ct = default)
    {
        var parsed = EnumText.TryParseModel(model, out var value) ? value : AttributionModel.LastTouch;
        return Ok(await attribution.JourneyAsync(conversionId, parsed, ct));
    }

    [HttpGet("budget-suggestions")]
    public async Task<ActionResult<BudgetSuggestionResponse>> BudgetSuggestions(
        [FromQuery] Guid advertiserId, [FromQuery] string? model = null, CancellationToken ct = default)
    {
        var parsed = EnumText.TryParseModel(model, out var value) ? value : AttributionModel.LastTouch;
        return Ok(await analytics.GetBudgetSuggestionsAsync(advertiserId, parsed, ct));
    }
}

[ApiController]
[Authorize]
[Route("api/v1/assistant")]
public sealed class AssistantController(AdPilot.Application.Assistant.AssistantService assistant) : ControllerBase
{
    [HttpPost("chat")]
    [EnableRateLimiting("assistant")]
    public async Task<ActionResult<AssistantChatResponse>> Chat(
        AssistantChatRequest request, CancellationToken ct) =>
        Ok(await assistant.ChatAsync(request, CorrelationIdMiddleware.Get(HttpContext), ct));
}

[ApiController]
[AllowAnonymous]
[Route("api/v1/ingest")]
public sealed class IngestController(
    IngestService ingest,
    AdPilot.Api.Security.ApiKeyAuthenticator authenticator) : ControllerBase
{
    [HttpPost("events")]
    [EnableRateLimiting("ingest")]
    [RequestSizeLimit(1_048_576)]
    public async Task<IActionResult> Events(IngestBatchRequest request, CancellationToken ct)
    {
        var key = await authenticator.RequireAsync(HttpContext, ct);
        var accepted = await ingest.IngestAsync(
            key.TenantId,
            request.Events,
            AdPilot.Api.Middleware.CorrelationIdMiddleware.Get(HttpContext),
            ct).ConfigureAwait(false);

        return Accepted(new IngestResponse(
            accepted, AdPilot.Api.Middleware.CorrelationIdMiddleware.Get(HttpContext)));
    }
}

[ApiController]
[Authorize]
[Route("api/v1/failed-events")]
public sealed class FailedEventsController(FailedEventService failed) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? status = null,
        CancellationToken ct = default) =>
        Ok((await failed.ListAsync(page, pageSize, status, ct)).ToResponse());

    [HttpPost("{id:guid}/retry")]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
    {
        await failed.RetryAsync(id, ct);
        return Accepted();
    }
}
