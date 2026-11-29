using System.Globalization;
using AdPilot.Application.Abstractions;
using AdPilot.Application.Settings;
using AdPilot.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json;

namespace AdPilot.Worker;

/// <summary>
/// Consumes the work queue with manual acknowledgements. Temporary errors go to
/// the retry queue with a per-message delay; permanent errors go straight to the
/// dead-letter queue. The original is acknowledged only after the retry or
/// dead-letter publish is confirmed.
/// </summary>
public sealed class EventConsumer(
    EventProcessor processor,
    IOptions<RabbitOptions> options,
    ILogger<EventConsumer> logger) : BackgroundService
{
    private readonly RabbitOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.User,
            Password = _options.Password,
            VirtualHost = _options.VirtualHost,
            AutomaticRecoveryEnabled = true,
            ClientProvidedName = "adpilot-worker",
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await RabbitMqTopology.DeclareAsync(connection, _options, stoppingToken);
                await using var channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(
                        publisherConfirmationsEnabled: true,
                        publisherConfirmationTrackingEnabled: true),
                    stoppingToken);

                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, args) =>
                {
                    try
                    {
                        await HandleAsync(channel, args, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Consumer handler failed");
                    }
                };

                await channel.BasicConsumeAsync(
                    queue: _options.EventsQueue, autoAck: false, consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation("Event consumer attached to {Queue}", _options.EventsQueue);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Event consumer could not attach; retrying in 5 seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs args, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetString(args.Body.Span);
        var attempt = ReadAttempt(args.BasicProperties);
        var correlationId = args.BasicProperties?.CorrelationId ?? args.BasicProperties?.MessageId ?? "unknown";
        var tenantId = ReadHeaderGuid(args.BasicProperties, "tenantId");

        EventMessage? message = null;
        try
        {
            message = Parse(body, tenantId, correlationId);
            using var scope = logger.BeginScope(new Dictionary<string, object?>
            {
                ["CorrelationId"] = correlationId,
                ["TenantId"] = tenantId,
                ["EventId"] = message.EventId,
            });

            var outcome = await processor.ProcessAsync(message, attempt, ct);
            switch (outcome.Kind)
            {
                case ProcessOutcomeKind.Processed:
                case ProcessOutcomeKind.Duplicate:
                    await channel.BasicAckAsync(args.DeliveryTag, false, ct);
                    break;
                case ProcessOutcomeKind.PermanentFailure:
                    await PublishDeadLetterAsync(channel, args, message, attempt, outcome.Reason ?? "Permanent failure", ct);
                    await channel.BasicAckAsync(args.DeliveryTag, false, ct);
                    break;
                default:
                    await RetryOrDeadLetterAsync(channel, args, message, attempt, ct);
                    break;
            }
        }
        catch (TransientEventException ex)
        {
            if (message is null)
            {
                await PublishDeadLetterAsync(channel, args, null, attempt, ex.Message, ct);
                await channel.BasicAckAsync(args.DeliveryTag, false, ct);
                return;
            }

            await RetryOrDeadLetterAsync(channel, args, message, attempt, ct);
        }
        catch (JsonException ex)
        {
            await PublishDeadLetterAsync(channel, args, null, attempt, "Malformed event payload: " + ex.Message, ct);
            await channel.BasicAckAsync(args.DeliveryTag, false, ct);
        }
        catch (Exception ex)
        {
            // The database is down or the broker half-failed. Leave the message
            // unacknowledged and back off instead of spinning.
            logger.LogWarning(ex, "Leaving message {EventId} unacknowledged", args.BasicProperties?.MessageId);
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            await channel.BasicNackAsync(args.DeliveryTag, false, requeue: true, ct);
        }
    }

    private async Task RetryOrDeadLetterAsync(
        IChannel channel, BasicDeliverEventArgs args, EventMessage message, int attempt, CancellationToken ct)
    {
        var next = attempt + 1;
        if (next >= _options.MaxAttempts)
        {
            await PublishDeadLetterAsync(channel, args, message, next, "Retry attempts exhausted.", ct);
        }
        else
        {
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                CorrelationId = message.CorrelationId,
                MessageId = message.EventId.ToString(),
                Expiration = TimeSpan.FromSeconds(5 * next).TotalMilliseconds.ToString("0"),
                Headers = new Dictionary<string, object?>
                {
                    ["tenantId"] = message.TenantId.ToString(),
                    ["attempt"] = next,
                },
            };
            await channel.BasicPublishAsync(
                exchange: string.Empty, routingKey: _options.RetryQueue, mandatory: true,
                basicProperties: properties, body: args.Body, cancellationToken: ct);
            logger.LogInformation(
                "Event {EventId} scheduled for retry attempt {Attempt}", message.EventId, next);
        }

        await channel.BasicAckAsync(args.DeliveryTag, false, ct);
    }

    private async Task PublishDeadLetterAsync(
        IChannel channel, BasicDeliverEventArgs args, EventMessage? message,
        int attempts, string reason, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            CorrelationId = message?.CorrelationId ?? args.BasicProperties?.CorrelationId,
            MessageId = message?.EventId.ToString() ?? args.BasicProperties?.MessageId,
            Type = "failed",
            Headers = new Dictionary<string, object?>
            {
                ["tenantId"] = (message?.TenantId ?? ReadHeaderGuid(args.BasicProperties, "tenantId")).ToString(),
                ["attempt"] = attempts,
                ["reason"] = reason,
            },
        };
        await channel.BasicPublishAsync(
            exchange: string.Empty, routingKey: _options.DeadLetterQueue, mandatory: true,
            basicProperties: properties, body: args.Body, cancellationToken: ct);

        logger.LogWarning(
            "Event {EventId} dead-lettered after {Attempts} attempt(s): {Reason}",
            properties.MessageId, attempts, reason);
    }

    private static EventMessage Parse(string body, Guid tenantId, string correlationId)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var eventId = root.GetProperty("eventId").GetGuid();
        var type = Enum.Parse<AdPilot.Domain.AdEventType>(root.GetProperty("type").GetString()!, true);
        var advertiserId = root.GetProperty("advertiserId").GetGuid();
        Guid? campaignId = root.TryGetProperty("campaignId", out var campaign)
                           && campaign.ValueKind == JsonValueKind.String
            ? campaign.GetGuid()
            : null;
        var userRef = root.GetProperty("userRef").GetString() ?? string.Empty;
        var revenue = ParseRevenue(root.TryGetProperty("revenue", out var money) ? money : default);
        var occurredAt = root.GetProperty("occurredAt").GetDateTime().ToUniversalTime();
        var hash = AdPilot.Application.Services.IngestService.Hash(
            eventId, type, advertiserId, campaignId, userRef, revenue, occurredAt);

        return new EventMessage(
            tenantId, eventId, type, advertiserId, campaignId, userRef, revenue,
            occurredAt, body, hash, correlationId);
    }

    private static decimal ParseRevenue(JsonElement money)
    {
        return money.ValueKind switch
        {
            JsonValueKind.Number => money.GetDecimal(),
            JsonValueKind.String => decimal.Parse(money.GetString()!, CultureInfo.InvariantCulture),
            JsonValueKind.Null => 0m,
            _ => 0m,
        };
    }

    private static int ReadAttempt(IReadOnlyBasicProperties? properties)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue("attempt", out var value))
        {
            return 0;
        }

        return value switch
        {
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
            int number => number,
            long number => (int)number,
            _ => 0,
        };
    }

    private static Guid ReadHeaderGuid(IReadOnlyBasicProperties? properties, string key)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue(key, out var value))
        {
            return Guid.Empty;
        }

        var text = value switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            string s => s,
            _ => null,
        };
        return Guid.TryParse(text, out var parsed) ? parsed : Guid.Empty;
    }
}
