using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AdPilot.Application.Dtos;
using AdPilot.Application.Services;
using AdPilot.Domain;
using AdPilot.Infrastructure.Messaging;
using AdPilot.Infrastructure.Persistence;
using AdPilot.Infrastructure.Security;
using Testcontainers.RabbitMq;

namespace AdPilot.IntegrationTests;

/// <summary>
/// W7 tests: ingestion queue, API keys, publisher confirms, and simulator validation.
/// Uses real RabbitMQ and SQL Server via Testcontainers.
/// </summary>
[Collection("api")]
public sealed class IngestQueueTests : IAsyncLifetime
{
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder().Build();
    private readonly ApiFixture _fixture = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        await _rabbit.StartAsync();
        await _fixture.InitializeAsync();

        // Override RabbitMQ connection to use test container
        Environment.SetEnvironmentVariable("RabbitMq__Host", _rabbit.GetHost());
        Environment.SetEnvironmentVariable("RabbitMq__Port", _rabbit.GetMappedPublicPort(5672).ToString());
        Environment.SetEnvironmentVariable("RabbitMq__Password", _rabbit.GetPassword());
    }

    public async Task DisposeAsync()
    {
        await _rabbit.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    private HttpClient CreateAuthenticatedClient(string apiKey)
    {
        var client = _fixture.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    private async Task<string> CreateApiKeyAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/v1/api-keys", null);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CreatedApiKeyDto>(Json);
        return body?.Key ?? throw new Exception("Failed to create API key");
    }

    /// <summary>
    /// W7.1: Valid batch with active X-Api-Key returns 202 Accepted with correlationId
    /// and queues persistent messages on the quorum queue.
    /// </summary>
    [Fact]
    public async Task ValidBatch_Returns202_AndQueuesMessages()
    {
        await using var scope = _fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdPilotDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();

        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "click",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "conversion",
                AdvertiserId = ApiFixture.AdvertiserA,
                Revenue = 100.00m,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var correlationId = Guid.NewGuid().ToString("N");

        authenticatedClient.DefaultRequestHeaders.Add("X-Correlation-ID", correlationId);
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<IngestResponse>(Json);
        Assert.NotNull(body);
        Assert.Equal(correlationId, body.CorrelationId);
        Assert.Equal(3, body.EventsQueued);

        // Verify messages were queued on the RabbitMQ quorum queue
        await using var rabbitConnection = await CreateRabbitConnectionAsync();
        await using var rabbitChannel = await rabbitConnection.CreateChannelAsync(cancellationToken: CancellationToken.None);
        var queueDeclareOk = await rabbitChannel.QueueDeclarePassiveAsync(RabbitMqTopology.EventsQueueName, cancellationToken: CancellationToken.None);
        Assert.True(queueDeclareOk.MessageCount >= 3, "Messages should be queued on the quorum queue");
    }

    /// <summary>
    /// W7.2a: Empty batch returns 400.
    /// </summary>
    [Fact]
    public async Task EmptyBatch_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var batch = new IngestBatchRequest { Events = new List<IngestEventDto>() };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        Assert.NotNull(problem);
        Assert.Contains("events", problem!.Errors!.Keys);
    }

    /// <summary>
    /// W7.2b: Batch > 500 events returns 400.
    /// </summary>
    [Fact]
    public async Task BatchOver500Events_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = Enumerable.Range(0, 501)
            .Select(i => new IngestEventDto
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = $"test-user-{i}",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            })
            .ToList();

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2c: Duplicate eventId in batch returns 400.
    /// </summary>
    [Fact]
    public async Task DuplicateEventIdInBatch_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var eventId = Guid.NewGuid();
        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = eventId,
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
            new()
            {
                EventId = eventId, // Duplicate
                Type = "click",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json);
        Assert.NotNull(problem);
        Assert.Contains("eventId", problem!.Errors!.Keys);
    }

    /// <summary>
    /// W7.2d: occurredAt > 5 min in future returns 400.
    /// </summary>
    [Fact]
    public async Task FutureOccurredAt_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(6), // 6 minutes in future
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2e: Conversion with campaignId returns 400.
    /// </summary>
    [Fact]
    public async Task ConversionWithCampaignId_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "conversion",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA, // Should be null for conversion
                Revenue = 100.00m,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2f: Negative revenue returns 400.
    /// </summary>
    [Fact]
    public async Task NegativeRevenue_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "conversion",
                AdvertiserId = ApiFixture.AdvertiserA,
                Revenue = -10.00m,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2g: Revenue with 3 decimals returns 400.
    /// </summary>
    [Fact]
    public async Task RevenueWithThreeDecimals_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "conversion",
                AdvertiserId = ApiFixture.AdvertiserA,
                Revenue = 100.123m,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2h: Missing campaignId on click returns 400.
    /// </summary>
    [Fact]
    public async Task ClickWithoutCampaignId_Returns400()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "click",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = null, // Required for click
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.3: Missing X-Api-Key returns 401.
    /// </summary>
    [Fact]
    public async Task MissingApiKey_Returns401()
    {
        var client = _fixture.CreateClient();
        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await client.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// W7.3: Invalid X-Api-Key returns 401.
    /// </summary>
    [Fact]
    public async Task InvalidApiKey_Returns401()
    {
        var client = _fixture.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "invalid-key-12345");
        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await client.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// W7.3: Revoked X-Api-Key returns 401.
    /// </summary>
    [Fact]
    public async Task RevokedApiKey_Returns401()
    {
        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);

        // Revoke the key
        var revokeResponse = await client.DeleteAsync($"/api/v1/api-keys/{apiKey}");
        Assert.Equal(System.Net.HttpStatusCode.NoContent, revokeResponse.StatusCode);

        // Try to use the revoked key
        var revokedClient = CreateAuthenticatedClient(apiKey);
        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await revokedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// W7.4: Unreachable/stopped RabbitMQ returns 503.
    /// </summary>
    [Fact]
    public async Task RabbitMqUnavailable_Returns503()
    {
        // Stop RabbitMQ
        await _rabbit.StopAsync();

        var client = _fixture.CreateClient();
        var apiKey = await CreateApiKeyAsync(client);
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new()
            {
                EventId = Guid.NewGuid(),
                Type = "impression",
                AdvertiserId = ApiFixture.AdvertiserA,
                CampaignId = ApiFixture.CampaignA,
                UserRef = "test-user-001",
                OccurredAt = DateTime.UtcNow.AddMinutes(-1),
            },
        };

        var batch = new IngestBatchRequest { Events = events };
        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", batch);

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);

        // Restart RabbitMQ for cleanup
        await _rabbit.StartAsync();
    }

    private async Task<IConnection> CreateRabbitConnectionAsync()
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbit.GetHost(),
            Port = _rabbit.GetMappedPublicPort(5672),
            UserName = _rabbit.GetUsername(),
            Password = _rabbit.GetPassword(),
        };
        return await factory.CreateConnectionAsync(CancellationToken.None);
    }
}

public static class RabbitMqTopology
{
    public static string EventsQueueName => "adpilot.events";
}
