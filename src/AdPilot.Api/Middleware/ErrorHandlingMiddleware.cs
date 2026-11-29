using System.Text.Json;
using AdPilot.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace AdPilot.Api.Middleware;

/// <summary>
/// One Problem Details shape for every failure: status, title, detail, traceId,
/// and the offending field for validation errors.
/// </summary>
public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    private static readonly JsonSerializerOptions ProblemJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (AppException ex)
        {
            await WriteAsync(context, (int)ex.Status, ex.Title, ex.Detail, ex.Field);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away; nothing to write.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error for {Method} {Path}", context.Request.Method, context.Request.Path);
            await WriteAsync(context, StatusCodes.Status500InternalServerError, "Unexpected error",
                "The request failed. Quote the correlation id when reporting it.");
        }
    }

    private static async Task WriteAsync(
        HttpContext context, int status, string title, string? detail, string? field = null)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        context.Response.Headers[CorrelationIdMiddleware.Header] = CorrelationIdMiddleware.Get(context);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path,
            Extensions =
            {
                ["traceId"] = CorrelationIdMiddleware.Get(context),
            },
        };

        if (field is not null)
        {
            problem.Extensions["errors"] = new Dictionary<string, string[]> { [field] = [detail ?? title] };
        }

        var json = JsonSerializer.Serialize(problem, ProblemJsonOptions);
        await context.Response.WriteAsync(json);
    }
}
