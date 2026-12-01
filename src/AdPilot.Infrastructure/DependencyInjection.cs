using AdPilot.Application.Abstractions;
using AdPilot.Application.Assistant;
using AdPilot.Application.Services;
using AdPilot.Application.Settings;
using AdPilot.Infrastructure.Assistant;
using AdPilot.Infrastructure.Attribution;
using AdPilot.Infrastructure.Messaging;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdPilot.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Default";

    public static IServiceCollection AddAdPilotInfrastructure(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.Section));
        services.AddOptions<CookieOptions>().Bind(configuration.GetSection(CookieOptions.Section));
        services.AddOptions<DemoOptions>().Bind(configuration.GetSection(DemoOptions.Section));
        services.AddOptions<RateLimitOptions>().Bind(configuration.GetSection(RateLimitOptions.Section));
        services.AddOptions<RabbitOptions>().Bind(configuration.GetSection(RabbitOptions.Section));
        services.AddOptions<PythonOptions>().Bind(configuration.GetSection(PythonOptions.Section));
        services.AddOptions<AssistantOptions>().Bind(configuration.GetSection(AssistantOptions.Section));
        services.AddOptions<ObservabilityOptions>().Bind(configuration.GetSection(ObservabilityOptions.Section));

        var connection = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException(
                "ConnectionStrings__Default is not configured. Run scripts/setup-env.sh and copy .env.example to .env.");
        }

        services.AddScoped<TenantScope>();
        services.AddScoped<ITenantScope>(sp => sp.GetRequiredService<TenantScope>());
        services.AddScoped<TenantSessionContextInterceptor>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IEventPublisher, RabbitMqEventPublisher>();
        services.AddHttpContextAccessor();
        services.AddMemoryCache();

        services.AddDbContext<AdPilotDbContext>((sp, options) =>
        {
            options.UseSqlServer(connection, sql =>
                sql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(3), null));
            options.AddInterceptors(sp.GetRequiredService<TenantSessionContextInterceptor>());
        });
        services.AddScoped<IAdPilotDbContext>(sp => sp.GetRequiredService<AdPilotDbContext>());

        services.AddScoped<AuthService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<AdvertiserService>();
        services.AddScoped<CampaignService>();
        services.AddScoped<SpendService>();
        services.AddScoped<AuditWriter>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<FailedEventService>();
        services.AddScoped<AnalyticsService>();
        services.AddScoped<AttributionService>();
        services.AddScoped<IngestService>();
        services.AddScoped<AssistantTools>();
        services.AddScoped<AssistantService>();

        services.AddHttpClient<IAttributionClient, PythonAttributionClient>((sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<PythonOptions>>().Value;
            http.BaseAddress = new Uri(options.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });

        var assistant = configuration.GetSection(AssistantOptions.Section).Get<AssistantOptions>();
        if (assistant is not null
            && string.Equals(assistant.Mode, "model", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(assistant.Endpoint)
            && !string.IsNullOrWhiteSpace(assistant.Model)
            && !string.IsNullOrWhiteSpace(assistant.ApiKey))
        {
            services.AddHttpClient<OpenAiCompatibleChatClient>(http =>
            {
                http.BaseAddress = new Uri(assistant.Endpoint);
                http.Timeout = TimeSpan.FromSeconds(20);
            });
            services.AddScoped<IModelClient>(sp =>
                new MicrosoftAiModelClient(
                    sp.GetRequiredService<OpenAiCompatibleChatClient>(),
                    sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MicrosoftAiModelClient>>()));
        }

        return services;
    }
}
