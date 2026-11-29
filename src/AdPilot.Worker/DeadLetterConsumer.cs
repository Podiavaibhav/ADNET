using AdPilot.Application.Abstractions;
using AdPilot.Application.Settings;
using AdPilot.Domain;
using AdPilot.Infrastructure;
using AdPilot.Infrastructure.Messaging;
using AdPilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;

namespace AdPilot.Worker;

/// <summary>
/// Saves each dead letter to FailedEvents exactly once. If the database is down
/// the message stays unacknowledged and the consumer backs off, so nothing is
/// lost and nothing spins.
/// </summary>
public sealed class DeadLetterConsumer(
    IServiceScopeFactory scopes,
    IClock clock,
    IOptions<RabbitOptions> options,
    ILogger<DeadLetterConsumer> logger) : BackgroundService
{
    private readonly RabbitOptions _rabbit = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbit.Host,
            Port = _rabbit.Port,
            UserName = _rabbit.User,
            Password = _rabbit.Password,
            VirtualHost = _rabbit.VirtualHost,
            AutomaticRecoveryEnabled = true,
            ClientProvidedName = "adpilot-dlq",
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await RabbitMqTopology.DeclareAsync(connection, _rabbit, stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 20, false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, args) =>
                {
                    try
                    {
                        await SaveAsync(channel, args, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Dead letter could not be saved; leaving it queued");
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                        await channel.BasicNackAsync(args.DeliveryTag, false, requeue: true, stoppingToken);
                    }
                };

                await channel.BasicConsumeAsync(
                    _rabbit.DeadLetterQueue, autoAck: false, consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation("Dead-letter consumer attached to {Queue}", _rabbit.DeadLetterQueue);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Dead-letter consumer could not attach; retrying in 5 seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task SaveAsync(IChannel channel, BasicDeliverEventArgs args, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetString(args.Body.Span);
        var headers = args.BasicProperties?.Headers;
        var tenantId = HeaderGuid(headers, "tenantId");
        var attempts = HeaderInt(headers, "attempt");
        var reason = HeaderString(headers, "reason") ?? "Event failed processing.";
        var correlationId = args.BasicProperties?.CorrelationId ?? "unknown";
        var eventId = Guid.TryParse(args.BasicProperties?.MessageId, out var parsed) ? parsed : Guid.Empty;

        if (tenantId == Guid.Empty || eventId == Guid.Empty)
        {
            logger.LogWarning("Dropping a dead letter without tenant or event id");
            await channel.BasicAckAsync(args.DeliveryTag, false, ct);
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var tenantScope = scope.ServiceProvider.GetRequiredService<ITenantScope>();
        tenantScope.Set(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<AdPilotDbContext>();

        var existing = await db.FailedEvents
            .FirstOrDefaultAsync(f => f.TenantId == tenantId && f.EventId == eventId, ct);
        if (existing is null)
        {
            db.FailedEvents.Add(new FailedEvent
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                EventId = eventId,
                CorrelationId = correlationId,
                Payload = body,
                Reason = reason.Length > 400 ? reason[..400] : reason,
                Attempts = attempts,
                Status = FailedEventStatus.Pending,
                CreatedAt = clock.UtcNow,
                UpdatedAt = clock.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            logger.LogWarning(
                "Saved failed event {EventId} for tenant {TenantId}", eventId, tenantId);
        }
        else if (existing.Status == FailedEventStatus.Retried)
        {
            existing.Status = FailedEventStatus.Pending;
            existing.Attempts += attempts;
            existing.Reason = reason.Length > 400 ? reason[..400] : reason;
            existing.UpdatedAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
            logger.LogInformation(
                "Restored failed event {EventId} from Retried to Pending for tenant {TenantId}", eventId, tenantId);
        }

        await channel.BasicAckAsync(args.DeliveryTag, false, ct);
    }

    private static Guid HeaderGuid(IDictionary<string, object?>? headers, string key) =>
        Guid.TryParse(HeaderString(headers, key), out var parsed) ? parsed : Guid.Empty;

    private static int HeaderInt(IDictionary<string, object?>? headers, string key)
    {
        var text = HeaderString(headers, key);
        return int.TryParse(text, out var parsed) ? parsed : 0;
    }

    private static string? HeaderString(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null || !headers.TryGetValue(key, out var value))
        {
            return null;
        }

        return value switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            string s => s,
            int i => i.ToString(),
            long l => l.ToString(),
            _ => value?.ToString(),
        };
    }
}
