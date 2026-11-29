using System.Net;
using System.Text.Json;

namespace AdPilot.Application.Common;

/// <summary>
/// A failure the API can translate straight into Problem Details. Use cases
/// throw this instead of returning magic values, so a controller never forgets
/// to map a permission or conflict failure.
/// </summary>
public class AppException : Exception
{
    public AppException(HttpStatusCode status, string title, string? detail = null, string? field = null)
        : base(detail ?? title)
    {
        Status = status;
        Title = title;
        Detail = detail;
        Field = field;
    }

    public HttpStatusCode Status { get; }
    public string Title { get; }
    public string? Detail { get; }
    public string? Field { get; }

    public static AppException NotFound(string what) =>
        new(HttpStatusCode.NotFound, "Not found", $"{what} was not found.");

    public static AppException Forbidden(string detail = "You do not have permission to do that.") =>
        new(HttpStatusCode.Forbidden, "Forbidden", detail);

    public static AppException Unauthorized(string detail = "Authentication is required.") =>
        new(HttpStatusCode.Unauthorized, "Unauthorized", detail);

    public static AppException Conflict(string detail, string? field = null) =>
        new(HttpStatusCode.Conflict, "Conflict", detail, field);

    public static AppException Validation(string detail, string? field = null) =>
        new(HttpStatusCode.BadRequest, "Validation failed", detail, field);

    public static AppException Unprocessable(string detail, string? field = null) =>
        new(HttpStatusCode.UnprocessableEntity, "Unprocessable request", detail, field);

    public static AppException TooManyRequests(string detail) =>
        new(HttpStatusCode.TooManyRequests, "Too many requests", detail);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(Total / (double)PageSize);

    public object ToResponse() => new
    {
        items = Items,
        page = Page,
        pageSize = PageSize,
        total = Total,
    };
}

public static class Paging
{
    public const int MaxPageSize = 100;

    public static (int Page, int PageSize) Normalize(int page, int pageSize)
    {
        var size = pageSize is < 1 or > MaxPageSize ? Math.Clamp(pageSize, 1, MaxPageSize) : pageSize;
        return (Math.Max(1, page), size);
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Default = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Default);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Default);
}
