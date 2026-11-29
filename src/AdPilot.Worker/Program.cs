using AdPilot.Infrastructure;
using AdPilot.Infrastructure.Messaging;
using AdPilot.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Formatting.Compact;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSerilog((services, configuration) => configuration
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("service", "adpilot-worker")
    .WriteTo.Console(new CompactJsonFormatter()));

builder.Services.AddAdPilotInfrastructure(builder.Configuration);
builder.Services.AddSingleton<EventProcessor>();
builder.Services.AddHostedService<EventConsumer>();
builder.Services.AddHostedService<DeadLetterConsumer>();

var host = builder.Build();
await host.RunAsync();
