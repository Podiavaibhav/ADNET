using AdPilot.Infrastructure;
using AdPilot.Infrastructure.Messaging;
using AdPilot.Infrastructure.Observability;
using AdPilot.Application.Settings;
using AdPilot.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Formatting.Compact;

var builder = Host.CreateApplicationBuilder(args);

// Read observability options early
var obsOptions = builder.Configuration.GetSection("Observability").Get<ObservabilityOptions>()!;

builder.Services.AddSerilog((services, loggerConfiguration) =>
{
    loggerConfiguration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("service", "adpilot-worker")
        .WriteTo.Console(new CompactJsonFormatter());

    if (!string.IsNullOrWhiteSpace(obsOptions?.LogstashHost))
    {
        var logstashSink = new LogstashTcpSink(
            obsOptions.LogstashHost,
            obsOptions.LogstashPort);
        loggerConfiguration.WriteTo.Sink(logstashSink);
    }
});

builder.Services.AddAdPilotInfrastructure(builder.Configuration);
builder.Services.AddSingleton<EventProcessor>();
builder.Services.AddHostedService<EventConsumer>();
builder.Services.AddHostedService<DeadLetterConsumer>();

var host = builder.Build();
await host.RunAsync();
