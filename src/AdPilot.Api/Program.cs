using System.Threading.RateLimiting;
using AdPilot.Api.Health;
using AdPilot.Api.Middleware;
using AdPilot.Api.Security;
using AdPilot.Infrastructure;
using AdPilot.Infrastructure.Observability;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Security;
using AdPilot.Application.Settings;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Formatting.Compact;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Fail fast: a missing signing key or connection string must not surface at first login.
static string Require(IConfiguration configuration, string key, int minimumLength = 1)
{
    var value = configuration[key];
    if (string.IsNullOrWhiteSpace(value) || value.Length < minimumLength)
    {
        throw new InvalidOperationException(
            $"Configuration '{key}' is required" + (minimumLength > 1 ? $" and must be at least {minimumLength} characters." : "."));
    }

    return value;
}

var connectionString = Require(builder.Configuration, "ConnectionStrings:Default");
var jwtKey = Require(builder.Configuration, "Jwt:SigningKey", 32);
var jwtIssuer = Require(builder.Configuration, "Jwt:Issuer");
var jwtAudience = Require(builder.Configuration, "Jwt:Audience");

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("service", "adpilot-api")
        .WriteTo.Console(new CompactJsonFormatter());

    var obsOptions = context.Configuration.GetSection("Observability").Get<ObservabilityOptions>();
    if (!string.IsNullOrWhiteSpace(obsOptions?.LogstashHost))
    {
        var logstashSink = new LogstashTcpSink(
            obsOptions.LogstashHost,
            obsOptions.LogstashPort);
        configuration.WriteTo.Sink(logstashSink);
    }
});

builder.Services.AddAdPilotInfrastructure(builder.Configuration);
builder.Services.AddSingleton<LoginRateLimiter>();
builder.Services.AddScoped<ApiKeyAuthenticator>();

builder.Services.AddControllers().AddJsonOptions(options =>
{
    // Money may arrive as a JSON string ("100.00") per the API contract.
    options.JsonSerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddProblemDetails();

// The dashboard response is the bulk of the bytes on the wire. Compress JSON
// (the default list covers text types only) so a slower connection spends less
// time waiting for the payload.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes
        .Concat(["application/json", "application/problem+json"]);
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub",
            RoleClaimType = "role",
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddHealthChecks()
    .AddCheck<SqlServerHealthCheck>("database", tags: ["ready"]);

var limits = builder.Configuration.GetSection("RateLimits").Get<AdPilot.Application.Settings.RateLimitOptions>()
             ?? new AdPilot.Application.Settings.RateLimitOptions();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("ingest", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            ApiKeyAuthenticator.PartitionKey(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.IngestBatchesPerMinutePerKey,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
    options.AddPolicy("assistant", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.UserId()?.ToString() ?? "anonymous",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.AssistantPerMinutePerUser,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.LoginPerMinutePerIpAndEmail,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();

app.UseResponseCompression();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseMiddleware<ErrorHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<ActiveUserMiddleware>();
app.UseAuthorization();

app.MapControllers();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = HealthResponseWriter.WriteAsync,
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    ResponseWriter = HealthResponseWriter.WriteAsync,
}).AllowAnonymous();

app.Run();

public partial class Program;
