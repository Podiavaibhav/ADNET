using AdPilot.Application.Abstractions;
using AdPilot.Application.Common;
using AdPilot.Application.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using System.Net;
using System.Text;

namespace AdPilot.Infrastructure.Messaging;

/// <summary>
/// Durable quorum queues with publisher confirms. A publish that is not
/// confirmed and routed throws, so the API answers 503 instead of pretending
/// the batch was accepted.
/// </summary>
public sealed class RabbitMqEventPublisher(
    IOptions<RabbitOptions> options,
    ILogger<RabbitMqEventPublisher> logger) : IEventPublisher, IAsyncDisposable
{
    private readonly RabbitOptions _options = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;

    public static CreateChannelOptions ConfirmChannelOptions => new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    public async Task PublishAsync(IReadOnlyList<EventMessage> messages, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var connection = await GetConnectionAsync(ct);
            await using var channel = await connection.CreateChannelAsync(ConfirmChannelOptions, ct);

            foreach (var message in messages)
            {
                var properties = new BasicProperties
                {
                    Persistent = true,
                    ContentType = "application/json",
                    ContentEncoding = "utf-8",
                    MessageId = message.EventId.ToString(),
                    CorrelationId = message.CorrelationId,
                    Type = message.Type.ToString(),
                    Headers = new Dictionary<string, object?>
                    {
                        ["tenantId"] = message.TenantId.ToString(),
                        ["attempt"] = 0,
                    },
                };

                var body = Encoding.UTF8.GetBytes(message.Payload);
                // mandatory: an unroutable message raises instead of vanishing.
                await channel.BasicPublishAsync(
                    exchange: string.Empty,
                    routingKey: _options.EventsQueue,
                    mandatory: true,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: ct);
            }
        }
        catch (Exception ex) when (ex is BrokerUnreachableException or AlreadyClosedException
                                       or OperationInterruptedException or TimeoutException)
        {
            logger.LogError("Event publish failed: {ErrorType}", ex.GetType().Name);
            _connection = null;
            throw new AppException(
                HttpStatusCode.ServiceUnavailable,
                "Event queue unavailable",
                "The batch was not queued. Retrying the same batch is safe.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.User,
            Password = _options.Password,
            VirtualHost = _options.VirtualHost,
            AutomaticRecoveryEnabled = true,
            ClientProvidedName = "adpilot-api",
        };

        _connection = await factory.CreateConnectionAsync(ct);
        await RabbitMqTopology.DeclareAsync(_connection, _options, ct);
        return _connection;
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _gate.Dispose();
    }
}

public static class RabbitMqTopology
{
    /// <summary>
    /// Declares the three quorum queues. The retry queue dead-letters back to
    /// the work queue after its per-message TTL expires, which gives a delayed
    /// retry without needing a plugin.
    /// </summary>
    public static async Task DeclareAsync(
        IConnection connection, RabbitOptions options, CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue: options.DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" },
            cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue: options.EventsQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = options.DeadLetterQueue,
                ["x-delivery-limit"] = 20,
            },
            cancellationToken: ct);

        await channel.QueueDeclareAsync(
            queue: options.RetryQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = options.EventsQueue,
                ["x-delivery-limit"] = 20,
            },
            cancellationToken: ct);
    }
}
