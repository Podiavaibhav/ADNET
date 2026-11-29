using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.Application.Services;
using AdPilot.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AdPilot.Api.Controllers;

[ApiController]
[Authorize(Roles = Roles.AgencyAdmin)]
[Route("api/v1/users")]
public sealed class UsersController(UserAdminService users) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null,
        [FromQuery] string? role = null, [FromQuery] bool? isActive = null, CancellationToken ct = default) =>
        Ok((await users.ListAsync(page, pageSize, search, role, isActive, ct)).ToResponse());

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest request, CancellationToken ct)
    {
        var created = await users.CreateAsync(request, ct);
        return CreatedAtAction(nameof(List), new { }, created);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<UserDto>> Update(
        Guid id, UpdateUserRequest request, CancellationToken ct) =>
        Ok(await users.UpdateAsync(id, request, ct));
}

[ApiController]
[Authorize(Roles = Roles.AgencyAdmin)]
[Route("api/v1/api-keys")]
public sealed class ApiKeysController(ApiKeyService keys) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await keys.ListAsync(ct));

    [HttpPost]
    public async Task<ActionResult<CreatedApiKeyDto>> Create(CancellationToken ct)
    {
        var created = await keys.CreateAsync(ct);
        return CreatedAtAction(nameof(List), new { }, created);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        await keys.RevokeAsync(id, ct);
        return NoContent();
    }
}

[ApiController]
[Authorize]
[Route("api/v1/advertisers")]
public sealed class AdvertisersController(AdvertiserService advertisers) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? search = null, [FromQuery] bool includeInactive = false,
        CancellationToken ct = default) =>
        Ok(await advertisers.ListAsync(search, includeInactive, ct));

    [HttpPost]
    [Authorize(Roles = Roles.AgencyAdmin)]
    public async Task<ActionResult<AdvertiserDto>> Create(AdvertiserRequest request, CancellationToken ct)
    {
        var created = await advertisers.CreateAsync(request, ct);
        return CreatedAtAction(nameof(List), new { }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = Roles.AgencyAdmin)]
    public async Task<ActionResult<AdvertiserDto>> Update(
        Guid id, AdvertiserRequest request, CancellationToken ct) =>
        Ok(await advertisers.UpdateAsync(id, request, ct));
}

[ApiController]
[Authorize(Roles = Roles.AgencyAdmin)]
[Route("api/v1/audit-logs")]
public sealed class AuditLogsController(AuditQueryService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? entity = null,
        [FromQuery] string? action = null, [FromQuery] Guid? actorId = null,
        [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null,
        CancellationToken ct = default) =>
        Ok((await audit.ListAsync(page, pageSize, entity, action, actorId, from, to, ct)).ToResponse());
}
