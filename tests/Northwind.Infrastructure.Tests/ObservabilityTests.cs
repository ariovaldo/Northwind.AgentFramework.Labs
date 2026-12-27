using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.Observability;

// Checks telemetry for agent, model and tool operations.
public class ObservabilityTests
{
    internal static ScriptedClient CreateOrderClient() => new((options, messages) =>
    {
        if (messages.Last().Role == ChatRole.Tool)
            return new(ChatRole.Assistant, "Shipped");
        var tool = options!.Tools!.Single(t => t.Name.Contains("Status"));
        return new(ChatRole.Assistant, [new FunctionCallContent("call1", tool.Name,
            new Dictionary<string, object?> { ["orderId"] = 10248 })]);
    }, new UsageDetails { InputTokenCount = 17, OutputTokenCount = 3 });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordsAgentChatAndToolOperations(bool stream)
    {
        using var root = new Activity("test").Start();
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is DependencyInjection.AgentSource or DependencyInjection.ChatSource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == root.TraceId)
                    spans.Enqueue(activity);
            }
        };
        ActivitySource.AddActivityListener(listener);

        var tokens = new ConcurrentQueue<int>();
        var durations = new ConcurrentQueue<double>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, subscriber) =>
        {
            if (instrument.Meter.Name is DependencyInjection.AgentSource or DependencyInjection.ChatSource)
                subscriber.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<int>((instrument, value, _, _) =>
        {
            if (instrument.Meter.Name == DependencyInjection.ChatSource &&
                instrument.Name == "gen_ai.client.token.usage" && Activity.Current?.TraceId == root.TraceId)
                tokens.Enqueue(value);
        });
        meter.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
        {
            if (instrument.Name == "gen_ai.client.operation.duration" && Activity.Current?.TraceId == root.TraceId)
                durations.Enqueue(value);
        });
        meter.Start();

        using var client = CreateOrderClient();
        var tools = new OrderTools(new OrderService(new AgentTests.Repository()));
        var agent = AgentTests.CreateFactory(client, tools, AgentTests.Conversation()).CreateCustomerSupportAgent();
        var response = stream
            ? (await agent.RunStreamingAsync("Order 10248").ToListAsync()).ToAgentResponse()
            : await agent.RunAsync("Order 10248");

        Assert.Equal("Shipped", response.Text);
        Assert.Equal(["chat", "execute_tool", "chat", "invoke_agent"],
            spans.Select(span => span.GetTagItem("gen_ai.operation.name") as string));
        var invocation = spans.Last();
        Assert.All(spans.Take(3), span => Assert.Equal(invocation.SpanId, span.ParentSpanId));
        Assert.Equal("GetOrderStatus", spans.ElementAt(1).GetTagItem("gen_ai.tool.name"));
        Assert.Equal(34, invocation.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Equal(6, invocation.GetTagItem("gen_ai.usage.output_tokens"));
        Assert.Equal([17, 3, 17, 3], tokens);
        Assert.Contains(durations, duration => duration > 0);
        Assert.All(spans, span => Assert.Null(span.GetTagItem("gen_ai.input.messages")));
    }
}
