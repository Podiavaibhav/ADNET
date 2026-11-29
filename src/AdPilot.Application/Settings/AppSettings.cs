namespace AdPilot.Application.Settings;

/// <summary>
/// Every setting the app requires is bound from environment variables and
/// validated at startup, so a missing key fails fast instead of at first login.
/// </summary>
public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
}

public sealed class CookieOptions
{
    public const string Section = "Cookies";
    public bool Secure { get; set; } = true;
    public string Name { get; set; } = "adpilot_refresh";
}

public sealed class DemoOptions
{
    public const string Section = "Demo";
    public bool Enabled { get; set; }
}

public sealed class RateLimitOptions
{
    public const string Section = "RateLimits";
    public int LoginPerMinutePerIpAndEmail { get; set; } = 5;
    public int IngestBatchesPerMinutePerKey { get; set; } = 60;
    public int AssistantPerMinutePerUser { get; set; } = 20;
}

public sealed class RabbitOptions
{
    public const string Section = "RabbitMq";
    public string Host { get; set; } = "rabbitmq";
    public int Port { get; set; } = 5672;
    public string User { get; set; } = "adpilot";
    public string Password { get; set; } = string.Empty;
    public string VirtualHost { get; set; } = "/";
    public string EventsQueue { get; set; } = "adpilot.events";
    public string RetryQueue { get; set; } = "adpilot.events.retry";
    public string DeadLetterQueue { get; set; } = "adpilot.events.dlq";
    public int MaxAttempts { get; set; } = 5;
}

public sealed class PythonOptions
{
    public const string Section = "AttributionService";
    public string BaseUrl { get; set; } = "http://attribution:8000";
    public string Token { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 60;
}

public sealed class AssistantOptions
{
    public const string Section = "Assistant";
    /// <summary>"guided" (default) or "model".</summary>
    public string Mode { get; set; } = "guided";
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
}

public sealed class ObservabilityOptions
{
    public const string Section = "Observability";
    public string? LogstashHost { get; set; }
    public int LogstashPort { get; set; } = 5000;
    /// <summary>Development-only: makes the worker fail for one event id.</summary>
    public string? FaultEventId { get; set; }
}

public sealed class CorsOptions
{
    public const string Section = "Cors";
    public string[] AllowedOrigins { get; set; } = [];
}
