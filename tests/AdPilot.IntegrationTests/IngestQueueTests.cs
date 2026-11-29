using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using AdPilot.IntegrationTests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace AdPilot.IntegrationTests;

/// <summary>
/// W7 tests: ingestion queue, API keys, publisher confirms, and simulator validation.
/// Uses real RabbitMQ and SQL Server via Testcontainers.
/// </summary>
[Collection("ingest")]
public sealed class IngestQueueTests : IAsyncLifetime
{
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:3.12-alpine").Build();
    private readonly ApiFixture _fixture = new();
    private HttpClient _adminClient = null!;
    private string _rabbitUser = "guest";
    private string _rabbitPass = "guest";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        await _rabbit.StartAsync();

        var host = _rabbit.Hostname;
        var port = _rabbit.GetMappedPublicPort(5672);
        var connStr = _rabbit.GetConnectionString();
        var uri = new Uri(connStr);
        var userInfo = uri.UserInfo.Split(':');
        var user = Uri.UnescapeDataString(userInfo[0]);
        var pass = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "guest";
        _rabbitUser = user;
        _rabbitPass = pass;

        Environment.SetEnvironmentVariable("RabbitMq__Host", host);
        Environment.SetEnvironmentVariable("RabbitMq__Port", port.ToString());
        Environment.SetEnvironmentVariable("RabbitMq__User", user);
        Environment.SetEnvironmentVariable("RabbitMq__Password", pass);

        _fixture.ExtraConfig["RabbitMq:Host"] = host;
        _fixture.ExtraConfig["RabbitMq:Port"] = port.ToString();
        _fixture.ExtraConfig["RabbitMq:User"] = user;
        _fixture.ExtraConfig["RabbitMq:Password"] = pass;

        await _fixture.InitializeAsync();

        _adminClient = await _fixture.SignInAsync(ApiFixture.AdminA);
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

    private async Task<string> CreateApiKeyAsync()
    {
        var (key, _) = await CreateApiKeyWithIdAsync();
        return key;
    }

    private async Task<(string Key, Guid Id)> CreateApiKeyWithIdAsync()
    {
        var response = await _adminClient.PostAsync("/api/v1/api-keys", null);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CreatedApiKeyDto>(Json);
        return (body?.Key ?? throw new Exception("Failed to create API key"), body!.Id);
    }

    /// <summary>
    /// W7.1: Valid batch with active X-Api-Key returns 202 Accepted with correlationId
    /// and queues persistent messages on the quorum queue.
    /// </summary>
    [Fact]
    public async Task ValidBatch_Returns202_AndQueuesMessages()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var correlationId = Guid.NewGuid().ToString("N");
        authenticatedClient.DefaultRequestHeaders.Add("X-Correlation-ID", correlationId);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
            new(Guid.NewGuid(), "click", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
            new(Guid.NewGuid(), "conversion", ApiFixture.AdvertiserA, null, "test-user-001", 100.00m, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<IngestResponse>(Json);
        Assert.NotNull(body);
        Assert.Equal(correlationId, body.CorrelationId);
        Assert.Equal(3, body.Accepted);

        // Verify messages were queued on the RabbitMQ quorum queue
        await using var rabbitConnection = await CreateRabbitConnectionAsync();
        await using var rabbitChannel = await rabbitConnection.CreateChannelAsync(cancellationToken: CancellationToken.None);
        var queueDeclareOk = await rabbitChannel.QueueDeclarePassiveAsync("adpilot.events", cancellationToken: CancellationToken.None);
        Assert.True(queueDeclareOk.MessageCount >= 3, "Messages should be queued on the quorum queue");
    }

    /// <summary>
    /// W7.2a: Empty batch returns 400.
    /// </summary>
    [Fact]
    public async Task EmptyBatch_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(new List<IngestEventDto>()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(Json);
        Assert.NotNull(problem);
        Assert.Contains("errors", problem!.Extensions.Keys);
    }

    /// <summary>
    /// W7.2b: Batch > 500 events returns 400.
    /// </summary>
    [Fact]
    public async Task BatchOver500Events_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = Enumerable.Range(0, 501)
            .Select(i => new IngestEventDto(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, $"test-user-{i}", null, DateTime.UtcNow.AddMinutes(-1)))
            .ToList();

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2c: Duplicate eventId in batch returns 400.
    /// </summary>
    [Fact]
    public async Task DuplicateEventIdInBatch_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var eventId = Guid.NewGuid();
        var events = new List<IngestEventDto>
        {
            new(eventId, "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
            new(eventId, "click", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2d: occurredAt > 5 min in future returns 400.
    /// </summary>
    [Fact]
    public async Task FutureOccurredAt_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(6)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2e: Conversion with campaignId returns 400.
    /// </summary>
    [Fact]
    public async Task ConversionWithCampaignId_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "conversion", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", 100.00m, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2f: Negative revenue returns 400.
    /// </summary>
    [Fact]
    public async Task NegativeRevenue_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "conversion", ApiFixture.AdvertiserA, null, "test-user-001", -10.00m, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2g: Revenue with 3 decimals returns 400.
    /// </summary>
    [Fact]
    public async Task RevenueWithThreeDecimals_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "conversion", ApiFixture.AdvertiserA, null, "test-user-001", 100.123m, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// W7.2h: Missing campaignId on click returns 400.
    /// </summary>
    [Fact]
    public async Task ClickWithoutCampaignId_Returns400()
    {
        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "click", ApiFixture.AdvertiserA, null, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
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
            new(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await client.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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
            new(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await client.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// W7.3: Revoked X-Api-Key returns 401.
    /// </summary>
    [Fact]
    public async Task RevokedApiKey_Returns401()
    {
        var (apiKey, apiKeyId) = await CreateApiKeyWithIdAsync();

        // Revoke the key
        var revokeResponse = await _adminClient.DeleteAsync($"/api/v1/api-keys/{apiKeyId}");
        Assert.Equal(HttpStatusCode.NoContent, revokeResponse.StatusCode);

        // Try to use the revoked key
        var revokedClient = CreateAuthenticatedClient(apiKey);
        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await revokedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// W7.4: Unreachable/stopped RabbitMQ returns 503.
    /// </summary>
    [Fact]
    public async Task RabbitMqUnavailable_Returns503()
    {
        // Stop RabbitMQ
        await _rabbit.StopAsync();

        var apiKey = await CreateApiKeyAsync();
        var authenticatedClient = CreateAuthenticatedClient(apiKey);

        var events = new List<IngestEventDto>
        {
            new(Guid.NewGuid(), "impression", ApiFixture.AdvertiserA, ApiFixture.CampaignA, "test-user-001", null, DateTime.UtcNow.AddMinutes(-1)),
        };

        var response = await authenticatedClient.PostAsJsonAsync("/api/v1/ingest/events", new IngestBatchRequest(events));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        // Restart RabbitMQ for cleanup
        await _rabbit.StartAsync();
    }

    private async Task<IConnection> CreateRabbitConnectionAsync()
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbit.Hostname,
            Port = _rabbit.GetMappedPublicPort(5672),
            UserName = _rabbitUser,
            Password = _rabbitPass,
        };
        return await factory.CreateConnectionAsync(CancellationToken.None);
    }
}
