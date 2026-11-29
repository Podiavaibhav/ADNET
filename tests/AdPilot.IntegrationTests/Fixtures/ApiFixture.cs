using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AdPilot.Api.Controllers;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Dtos;
using AdPilot.Application.Settings;
using AdPilot.Domain;
using AdPilot.Infrastructure.Messaging;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Security;
using AdPilot.Infrastructure.Setup;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Testcontainers.MsSql;

namespace AdPilot.IntegrationTests.Fixtures;

/// <summary>
/// One SQL Server container per test collection, provisioned exactly like a real
/// install: sa only to create the database and logins, then migrations as
/// adpilot_migrator, and the API running as adpilot_app.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    static ApiFixture()
    {
        // Colima publishes the Docker socket through a path that the Testcontainers
        // resource reaper cannot bind-mount. The container is disposed explicitly by
        // DisposeAsync, so the reaper is not needed here. CI on Linux keeps it.
        var dockerHost = Environment.GetEnvironmentVariable("DOCKER_HOST") ?? string.Empty;
        if (dockerHost.Contains(".colima", StringComparison.OrdinalIgnoreCase))
        {
            Environment.SetEnvironmentVariable("TESTCONTAINERS_RYUK_DISABLED", "true");
        }
    }

    public const string Password = "Test_Passw0rd!2026";
    private const string DatabaseName = "AdPilotTest";
    private const string AppUser = "adpilot_app";
    private const string AppPassword = "Test_App_Passw0rd_1";
    private const string MigratorUser = "adpilot_migrator";
    private const string MigratorPassword = "Test_Migrator_Passw0rd_1";

    public static readonly Guid TenantA = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    public static readonly Guid TenantB = Guid.Parse("b0000000-0000-0000-0000-000000000001");
    public static readonly Guid AdvertiserA = Guid.Parse("a0000000-0000-0000-0000-0000000000a1");
    public static readonly Guid AdvertiserB = Guid.Parse("b0000000-0000-0000-0000-0000000000b1");
    public static readonly Guid CampaignA = Guid.Parse("a0000000-0000-0000-0000-0000000000c1");
    public static readonly Guid CampaignB = Guid.Parse("b0000000-0000-0000-0000-0000000000c1");

    public const string AdminA = "admin@alpha.test";
    public const string ManagerA = "manager@alpha.test";
    public const string ViewerA = "viewer@alpha.test";
    public const string AdminB = "admin@beta.test";

    private readonly MsSqlContainer _database = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword("Test_Container_Passw0rd!1")
        .Build();

    public string BootstrapConnection { get; private set; } = string.Empty;
    public string MigratorConnection { get; private set; } = string.Empty;
    public string AppConnection { get; private set; } = string.Empty;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    internal Dictionary<string, string?> ExtraConfig { get; } = new();

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        await _database.StartAsync();

        var builder = new SqlConnectionStringBuilder(_database.GetConnectionString());
        var server = builder.DataSource;
        var saPassword = builder.Password;

        string Build(string database, string user, string password) =>
            new SqlConnectionStringBuilder
            {
                DataSource = server,
                InitialCatalog = database,
                UserID = user,
                Password = password,
                TrustServerCertificate = true,
                Encrypt = false,
                MultipleActiveResultSets = false,
            }.ConnectionString;

        BootstrapConnection = Build("master", "sa", saPassword);
        MigratorConnection = Build(DatabaseName, MigratorUser, MigratorPassword);
        AppConnection = Build(DatabaseName, AppUser, AppPassword);

        await new DatabaseProvisioner().ProvisionAsync(new DatabaseProvisioner.Options(
            BootstrapConnection, MigratorConnection, AppConnection,
            MigratorUser, MigratorPassword, AppUser, AppPassword));

        var options = new DbContextOptionsBuilder<AdPilotDbContext>()
            .UseSqlServer(MigratorConnection)
            .Options;
        await using (var db = new AdPilotDbContext(options, new TenantScope()))
        {
            await db.Database.MigrateAsync();
        }

        await SeedAsync(options);

        ConfigureEnvironment(AppConnection);
        Factory = new ApiWebFactory(ExtraConfig);
        _ = Factory.Server; // build the host now so configuration errors fail fast
    }

    private async Task SeedAsync(DbContextOptions<AdPilotDbContext> options)
    {
        var passwords = new PasswordService();
        var hash = passwords.Hash(Password);
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);

        // The RLS block predicate applies to every writer, including the owner, so the
        // fixture sets SESSION_CONTEXT for the tenant whose rows it is inserting.
        async Task SeedTenantAsync(Guid tenantId, Action<AdPilotDbContext> add)
        {
            var scope = new TenantScope();
            scope.Set(tenantId);
            var tenantOptions = new DbContextOptionsBuilder<AdPilotDbContext>()
                .UseSqlServer(MigratorConnection)
                .AddInterceptors(new TenantSessionContextInterceptor(scope))
                .Options;
            await using var db = new AdPilotDbContext(tenantOptions, scope);
            add(db);
            await db.SaveChangesAsync();
        }

        await using (var db = new AdPilotDbContext(options, new TenantScope()))
        {
            db.Tenants.AddRange(
                new Tenant { Id = TenantA, Name = "Alpha Agency" },
                new Tenant { Id = TenantB, Name = "Beta Agency" });
            await db.SaveChangesAsync();
        }

        await SeedTenantAsync(TenantA, db =>
        {
            db.Advertisers.Add(
                new Advertiser { Id = AdvertiserA, TenantId = TenantA, Name = "Alpha Client", CreatedAt = now });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), TenantId = TenantA, Email = AdminA, NormalizedEmail = AdminA,
                PasswordHash = hash, Role = Roles.AgencyAdmin, CreatedAt = now,
            });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), TenantId = TenantA, Email = ManagerA, NormalizedEmail = ManagerA,
                PasswordHash = hash, Role = Roles.CampaignManager, CreatedAt = now,
            });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), TenantId = TenantA, AdvertiserId = AdvertiserA, Email = ViewerA,
                NormalizedEmail = ViewerA, PasswordHash = hash, Role = Roles.AdvertiserViewer, CreatedAt = now,
            });
            db.Campaigns.Add(new Campaign
            {
                Id = CampaignA, TenantId = TenantA, AdvertiserId = AdvertiserA, Name = "Alpha Always-On",
                Channel = Channel.Search, Status = CampaignStatus.Active,
                StartDate = today.AddDays(-10), EndDate = today.AddDays(20), Budget = 100_000m,
                CreatedAt = now,
            });
        });

        await SeedTenantAsync(TenantB, db =>
        {
            db.Advertisers.Add(
                new Advertiser { Id = AdvertiserB, TenantId = TenantB, Name = "Beta Client", CreatedAt = now });
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), TenantId = TenantB, Email = AdminB, NormalizedEmail = AdminB,
                PasswordHash = hash, Role = Roles.AgencyAdmin, CreatedAt = now,
            });
            db.Campaigns.Add(new Campaign
            {
                Id = CampaignB, TenantId = TenantB, AdvertiserId = AdvertiserB, Name = "Beta Always-On",
                Channel = Channel.Social, Status = CampaignStatus.Active,
                StartDate = today.AddDays(-10), EndDate = today.AddDays(20), Budget = 100_000m,
                CreatedAt = now,
            });
        });
    }

    public AdPilotDbContext CreateDbContext(Guid? tenantId = null)
    {
        var scope = new TenantScope();
        if (tenantId is not null)
        {
            scope.Set(tenantId);
        }

        var options = new DbContextOptionsBuilder<AdPilotDbContext>()
            .UseSqlServer(AppConnection)
            .AddInterceptors(new TenantSessionContextInterceptor(scope))
            .Options;
        return new AdPilotDbContext(options, scope);
    }

    public HttpClient CreateClient() => Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    public async Task<HttpClient> SignInAsync(string email)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = Password });
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginResponse>(Json);
        Assert.NotNull(body);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body!.AccessToken);
        return client;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    /// <summary>
    /// Program reads its required settings before the host is built, so the test
    /// configuration has to be in the environment, not in ConfigureAppConfiguration.
    /// </summary>
    private static void ConfigureEnvironment(string connectionString)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings__Default"] = connectionString,
            ["Jwt__Issuer"] = "adpilot-tests",
            ["Jwt__Audience"] = "adpilot-tests",
            ["Jwt__SigningKey"] = new string('k', 64),
            ["Cookies__Secure"] = "false",
            ["Demo__Enabled"] = "false",
            ["RateLimits__LoginPerMinutePerIpAndEmail"] = "1000",
            ["RateLimits__IngestBatchesPerMinutePerKey"] = "1000",
            ["RateLimits__AssistantPerMinutePerUser"] = "1000",
            ["RabbitMq__Host"] = Environment.GetEnvironmentVariable("RabbitMq__Host") ?? "127.0.0.1",
            ["RabbitMq__Port"] = Environment.GetEnvironmentVariable("RabbitMq__Port") ?? "1",
            ["RabbitMq__User"] = Environment.GetEnvironmentVariable("RabbitMq__User") ?? "guest",
            ["RabbitMq__Password"] = Environment.GetEnvironmentVariable("RabbitMq__Password") ?? "unused",
            ["AttributionService__BaseUrl"] = "http://127.0.0.1:1",
            ["AttributionService__Token"] = "unused",
            ["Assistant__Mode"] = "guided",
            ["Cors__AllowedOrigins__0"] = "http://localhost",
        };

        foreach (var (key, value) in values)
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }

    private sealed class ApiWebFactory(Dictionary<string, string?> extraConfig) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            if (extraConfig.Count > 0)
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(extraConfig);
                });
            }
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAttributionClient>();
                services.AddSingleton<IAttributionClient, LocalAttributionClient>();

                if (extraConfig.TryGetValue("RabbitMq:Host", out var rabbitHost) && rabbitHost is not null)
                {
                    int.TryParse(extraConfig.GetValueOrDefault("RabbitMq:Port"), out var rabbitPort);
                    var rabbitOptions = new RabbitOptions
                    {
                        Host = rabbitHost,
                        Port = rabbitPort > 0 ? rabbitPort : 5672,
                        User = extraConfig.GetValueOrDefault("RabbitMq:User") ?? "guest",
                        Password = extraConfig.GetValueOrDefault("RabbitMq:Password") ?? "guest",
                    };
                    services.RemoveAll<IEventPublisher>();
                    services.AddSingleton<IEventPublisher>(sp =>
                        new RabbitMqEventPublisher(
                            Options.Create(rabbitOptions),
                            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RabbitMqEventPublisher>>()));
                }
            });
        }
    }

    /// <summary>
    /// Same arithmetic as the Python service, so attribution flows can be tested
    /// without the container. It is never used to claim the Python service works.
    /// </summary>
    private sealed class LocalAttributionClient : IAttributionClient
    {
        public Task<IReadOnlyList<AttributionCreditResult>> AttributeAsync(
            IReadOnlyList<AttributionConversionInput> conversions, CancellationToken ct)
        {
            var results = new List<AttributionCreditResult>();
            foreach (var conversion in conversions)
            {
                var cents = decimal.ToInt64(conversion.Revenue * 100m);
                foreach (var model in Enum.GetValues<AttributionModel>())
                {
                    foreach (var split in AttributionMath.Allocate(model, cents, conversion.Touches.Count))
                    {
                        var touch = conversion.Touches[split.TouchIndex];
                        results.Add(new AttributionCreditResult(
                            conversion.ConversionId, model, touch.TouchId, touch.CampaignId,
                            split.Fraction, split.Revenue));
                    }
                }
            }

            return Task.FromResult<IReadOnlyList<AttributionCreditResult>>(results);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
