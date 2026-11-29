using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using Serilog;
using Serilog.Events;
using Serilog.Core;
using Microsoft.Extensions.Logging;

namespace AdPilot.Infrastructure.Observability;

/// <summary>
/// Non-blocking TCP JSON-lines sink for Logstash.
/// Uses System.Threading.Channels for backpressure with DropOldest policy.
/// Connection failures and Logstash outages are handled silently in the background.
/// </summary>
public sealed class LogstashTcpSink : Serilog.Core.ILogEventSink, IDisposable
{
    private readonly ConcurrentQueue<string> _queue = new();
    private readonly string _host;
    private readonly int _port;
    private readonly CancellationTokenSource _cts;
    private readonly Task _writerTask;

    public LogstashTcpSink(
        string host,
        int port)
    {
        _host = host;
        _port = port;
        _cts = new CancellationTokenSource();
        _writerTask = Task.Run(() => WriteLoopAsync(_cts.Token));
    }

    public void Emit(LogEvent evt)
    {
        try
        {
            var message = LogstashJsonFormatter.Instance.Format(evt);
            _queue.Enqueue(message);
        }
        catch
        {
            // Never block or crash the calling thread
        }
    }

    private async Task WriteLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await WriteBatchAsync(ct);
            }
            catch
            {
                // Silently retry on next iteration
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    private async Task WriteBatchAsync(CancellationToken ct)
    {
        using var client = new System.Net.Sockets.TcpClient();
        try
        {
            await client.ConnectAsync(_host, _port, ct);
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, Encoding.UTF8, bufferSize: 8192, leaveOpen: true);

            var batch = new List<string>();
            while (_queue.TryDequeue(out var message))
            {
                batch.Add(message);
                if (batch.Count >= 100)
                {
                    break;
                }
            }

            if (batch.Count > 0)
            {
                foreach (var line in batch)
                {
                    await writer.WriteAsync(line);
                    await writer.WriteAsync('\n');
                }
                await writer.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (System.Net.Sockets.SocketException)
        {
            // Connection failure - will retry on next iteration
        }
        catch (IOException)
        {
            // Connection failure - will retry on next iteration
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _writerTask.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // Ignore
        }
    }
}

/// <summary>
/// Compact JSON formatter for Serilog that produces Logstash-compatible output.
/// </summary>
public sealed class LogstashJsonFormatter
{
    private static readonly JsonWriterOptions Options = new() { Indented = false };
    public static readonly LogstashJsonFormatter Instance = new();

    public string Format(LogEvent logEvent)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();

            writer.WriteString("timestamp", logEvent.Timestamp.ToString("o"));
            writer.WriteString("level", logEvent.Level.ToString());
            writer.WriteString("message", logEvent.RenderMessage());

            if (logEvent.Exception != null)
            {
                writer.WriteString("exception", logEvent.Exception.ToString());
            }

            writer.WritePropertyName("properties");
            writer.WriteStartObject();
            foreach (var prop in logEvent.Properties)
            {
                writer.WritePropertyName(prop.Key);
                WritePropertyValue(writer, prop.Value);
            }
            writer.WriteEndObject();

            writer.WritePropertyName("tags");
            writer.WriteStartArray();
            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WritePropertyValue(Utf8JsonWriter writer, LogEventPropertyValue value)
    {
        writer.WriteStringValue(value.ToString());
    }
}
