using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.AI.Workflows;

// Tests parallel specialist execution and the synthesis of their findings.
public class MultiAgentCancellationWorkflowTests
{
    [Fact]
    public async Task SpecialistsOverlapAndOnlySupportReceivesBothAnalyses()
    {
        var orders = new OrderService(new AgentTests.Repository());
        var orderStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var policyStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            Interlocked.Increment(ref calls);
            Assert.Empty(options?.Tools ?? []);
            var prompt = Assert.Single(messages, m => m.Role == ChatRole.User).Text;
            if (prompt.StartsWith("Order 10249"))
            {
                Assert.DoesNotContain("cancellation.md", prompt);
                return new(ChatRole.Assistant, "Operational note");
            }
            if (prompt.StartsWith("[cancellation.md]"))
            {
                Assert.DoesNotContain("10249", prompt);
                return new(ChatRole.Assistant, "Policy note");
            }

            Assert.Contains("Business decision: Pending. Cancellation requires confirmation.", prompt);
            Assert.Contains("Order notes: Operational note", prompt);
            Assert.Contains("Policy notes: Policy note", prompt);
            return new(ChatRole.Assistant, "Final answer");
        }).AsBuilder().Use(async (messages, options, next, token) =>
        {
            var prompt = messages.Single(m => m.Role == ChatRole.User).Text;
            if (prompt.StartsWith("Order 10249"))
            {
                orderStarted.SetResult();
                await policyStarted.Task.WaitAsync(token);
            }
            else if (prompt.StartsWith("[cancellation.md]"))
            {
                policyStarted.SetResult();
                await orderStarted.Task.WaitAsync(token);
            }
            await next(messages, options, token);
        }).Build();
        var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
        var workflow = MultiAgentCancellationWorkflow.Build(orders, (_, _, _) =>
            Task.FromResult<IReadOnlyList<PolicyMatch>>([new("cancellation.md", "Pending", "Confirm first.", 1)]), factory);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var answer = await CancellationSupportWorkflow.RunAsync(workflow, 10249, timeout.Token);

        Assert.Equal("Final answer", answer);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task FailedOrderAgentPreventsFinalAnswer()
    {
        var orders = new OrderService(new AgentTests.Repository());
        var calls = 0;
        using var client = new ScriptedClient((_, _) =>
        {
            calls++;
            throw new HttpRequestException("Offline");
        });
        var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
        var workflow = MultiAgentCancellationWorkflow.Build(orders, (_, _, _) =>
            Task.FromResult<IReadOnlyList<PolicyMatch>>([]), factory);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CancellationSupportWorkflow.RunAsync(workflow, 10249, default));
        Assert.IsType<HttpRequestException>(failure.InnerException);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(true, "Policy search unavailable.")]
    [InlineData(false, "No matching policies found.")]
    public async Task MissingInputsSkipSpecialists(bool offline, string expected)
    {
        var orders = new OrderService(new AgentTests.Repository());
        var calls = 0;
        using var client = new ScriptedClient((_, messages) =>
        {
            calls++;
            var prompt = Assert.Single(messages, m => m.Role == ChatRole.User).Text;
            Assert.Contains("Business decision: Order not found.", prompt);
            Assert.Contains(expected, prompt);
            return new(ChatRole.Assistant, "Missing order");
        });
        var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
        var workflow = MultiAgentCancellationWorkflow.Build(orders, (_, _, _) =>
            offline ? throw new HttpRequestException() : Task.FromResult<IReadOnlyList<PolicyMatch>>([]), factory);

        Assert.Equal("Missing order", await CancellationSupportWorkflow.RunAsync(workflow, 99999, default));
        Assert.Equal(1, calls);
    }
}
