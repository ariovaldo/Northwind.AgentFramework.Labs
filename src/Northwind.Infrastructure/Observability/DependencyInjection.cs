using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Northwind.Infrastructure.Observability;

// Configures telemetry collection for the solution.
public static class DependencyInjection
{
    // Names the activity source for model calls.
    internal const string ChatSource = "Northwind.Chat";
    // Names the activity source for agent operations.
    internal const string AgentSource = "Northwind.AI";

    // Configures telemetry for API and AI operations.
    public static IServiceCollection AddObservability(this IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("Observability:Enabled"))
            return services;

        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("Northwind.Api"))
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddSource(AgentSource, ChatSource))
            .WithMetrics(metrics => metrics
                .AddMeter(AgentSource, ChatSource)
                // Both libraries label their metrics as chat. Count tokens only at the client.
                .AddView(instrument => instrument.Meter.Name != AgentSource ? null
                    : instrument.Name == "gen_ai.client.operation.duration"
                        ? new MetricStreamConfiguration { Name = "northwind.agent.duration" }
                        : MetricStreamConfiguration.Drop));

        foreach (var destination in configuration.GetSection("Observability:Endpoints").GetChildren())
        {
            if (string.IsNullOrWhiteSpace(destination.Value))
                continue;

            var endpoint = new Uri(destination.Value);
            void Configure(OtlpExporterOptions options)
            {
                options.Protocol = OtlpExportProtocol.Grpc;
                options.Endpoint = endpoint;
            }

            telemetry.WithTracing(tracing => tracing.AddOtlpExporter(destination.Key, Configure))
                .WithMetrics(metrics => metrics.AddOtlpExporter(destination.Key, Configure))
                .WithLogging(logging => logging.AddOtlpExporter(destination.Key, Configure));
        }

        return services;
    }
}
