using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Middleware;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.Observability;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

// Sends a synthetic turn to verify dashboard telemetry.
public class DashboardSmokeTests
{
    [DashboardFact]
    [Trait("Category", "Dashboards")]
    public async Task SendSyntheticTurn()
    {
        var target = Environment.GetEnvironmentVariable("NORTHWIND_OTLP");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Observability:Enabled"] = "true",
            ["Observability:Endpoints:Aspire"] = target == "Grafana" ? null : "http://127.0.0.1:4317",
            ["Observability:Endpoints:Grafana"] = target == "Aspire" ? null : "http://127.0.0.1:14317"
        }).Build();

        using var provider = new ServiceCollection()
            .AddLogging()
            .AddObservability(config)
            .BuildServiceProvider();
        var traces = provider.GetRequiredService<TracerProvider>();
        var metrics = provider.GetRequiredService<MeterProvider>();
        using var client = ObservabilityTests.CreateOrderClient();
        var tools = new OrderTools(new OrderService(new AgentTests.Repository()));
        var factory = new SupportAgentFactory(client, tools, AgentTests.Conversation(),
            ActivatorUtilities.CreateInstance<AgentMiddleware>(provider),
            ActivatorUtilities.CreateInstance<FunctionCallingMiddleware>(provider),
            ActivatorUtilities.CreateInstance<ChatClientMiddleware>(provider));
        var agent = factory.CreateCustomerSupportAgent("NorthwindDemo");
        var response = await agent.RunAsync("Order 10248");
        Assert.Equal("Shipped", response.Text);
        Assert.True(traces.ForceFlush());
        Assert.True(metrics.ForceFlush());
    }
}

// Enables the telemetry test according to the dashboard configuration.
public sealed class DashboardFactAttribute : FactAttribute
{
    public DashboardFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NORTHWIND_OTLP") is not ("1" or "Aspire" or "Grafana"))
            Skip = "Set NORTHWIND_OTLP=1 to send a simulated turn to the local dashboards.";
    }
}
