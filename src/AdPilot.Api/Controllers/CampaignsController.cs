using AdPilot.Application.Dtos;
using AdPilot.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AdPilot.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/campaigns")]
public sealed class CampaignsController(
    CampaignService campaigns,
    SpendService spend,
    AnalyticsService analytics) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null,
        [FromQuery] Guid? advertiserId = null, [FromQuery] string? channel = null,
        [FromQuery] string? status = null, [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null, [FromQuery] string? sort = null,
        [FromQuery] string? direction = null, CancellationToken ct = default) =>
        Ok((await campaigns.ListAsync(
            page, pageSize, search, advertiserId, channel, status, from, to, sort, direction, ct)).ToResponse());

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CampaignDetailDto>> Get(Guid id, CancellationToken ct) =>
        Ok(await campaigns.GetAsync(id, ct));

    [HttpPost]
    public async Task<ActionResult<CampaignDto>> Create(CampaignRequest request, CancellationToken ct)
    {
        var created = await campaigns.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<CampaignDto>> Update(
        Guid id, CampaignRequest request, CancellationToken ct) =>
        Ok(await campaigns.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await campaigns.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/status")]
    public async Task<ActionResult<CampaignDto>> ChangeStatus(
        Guid id, CampaignStatusRequest request, CancellationToken ct) =>
        Ok(await campaigns.ChangeStatusAsync(id, request, ct));

    [HttpGet("{id:guid}/spend")]
    public async Task<IActionResult> Spend(
        Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok((await spend.ListAsync(id, page, pageSize, ct)).ToResponse());

    [HttpPost("{id:guid}/spend")]
    public async Task<ActionResult<RecordSpendResponse>> RecordSpend(
        Guid id,
        RecordSpendRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var result = await spend.RecordAsync(id, request.Amount, idempotencyKey ?? string.Empty, ct);
        return result.Replayed ? Ok(result) : CreatedAtAction(nameof(RecordSpend), new { id }, result);
    }

    [HttpGet("{id:guid}/performance")]
    public async Task<ActionResult<CampaignPerformanceDto>> Performance(
        Guid id, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        [FromQuery] string? model = null, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? today;
        var start = from ?? end.AddDays(-29);
        var attributionModel = AdPilot.Domain.EnumText.TryParseModel(model, out var parsed)
            ? parsed
            : AdPilot.Domain.AttributionModel.LastTouch;
        return Ok(await analytics.GetCampaignPerformanceAsync(id, start, end, attributionModel, ct));
    }
}
