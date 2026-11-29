using AdPilot.Api.Middleware;
using AdPilot.Api.Security;
using AdPilot.Application.Dtos;
using AdPilot.Application.Services;
using AdPilot.Application.Settings;
using AdPilot.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using AppCookieOptions = AdPilot.Application.Settings.CookieOptions;

namespace AdPilot.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    AuthService auth,
    LoginRateLimiter limiter,
    IOptions<AppCookieOptions> cookieSettings) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(
        LoginRequest request, CancellationToken ct)
    {
        limiter.Check(HttpContext.Connection.RemoteIpAddress?.ToString(), request.Email);
        var result = await auth.LoginAsync(request.Email, request.Password, ct);
        SetRefreshCookie(result.RefreshToken, result.RefreshExpiresAt);
        return Ok(result.Response);
    }

    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [HttpPost("refresh")]
    public async Task<ActionResult<LoginResponse>> Refresh(CancellationToken ct)
    {
        var token = Request.Cookies[cookieSettings.Value.Name];
        if (string.IsNullOrWhiteSpace(token))
        {
            return Unauthorized(Problem("Refresh cookie is missing.", 401));
        }

        var result = await auth.RefreshAsync(token, ct);
        SetRefreshCookie(result.RefreshToken, result.RefreshExpiresAt);
        return Ok(result.Response);
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(Request.Cookies[cookieSettings.Value.Name], ct);
        Response.Cookies.Delete(cookieSettings.Value.Name, new Microsoft.AspNetCore.Http.CookieOptions
        {
            Path = "/api/v1/auth",
            Secure = cookieSettings.Value.Secure,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
        });
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserSummary>> Me(CancellationToken ct)
    {
        var userId = User.UserId() ?? throw new InvalidOperationException("Missing sub claim.");
        return Ok(await auth.MeAsync(userId, ct));
    }

    private void SetRefreshCookie(string token, DateTime expiresAt)
    {
        Response.Cookies.Append(cookieSettings.Value.Name, token, new Microsoft.AspNetCore.Http.CookieOptions
        {
            HttpOnly = true,
            Secure = cookieSettings.Value.Secure,
            SameSite = SameSiteMode.Strict,
            Path = "/api/v1/auth",
            Expires = expiresAt,
            IsEssential = true,
        });
    }

    private object Problem(string detail, int status) => new
    {
        title = "Unauthorized",
        status,
        detail,
        traceId = CorrelationIdMiddleware.Get(HttpContext),
    };
}
