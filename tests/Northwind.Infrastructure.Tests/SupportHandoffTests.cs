using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.MultiAgent.Handoff;
using Northwind.Infrastructure.AI.Tools;

// Tests specialist continuity and handoff limits.
public class SupportHandoffTests
{
    [Fact]
    public async Task OrderAgentKeepsTheNextTurn()
    {
        var repository = new AgentTests.Repository();
        var calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            var tools = options!.Tools!;
            if (++calls == 1)
                return Transfer(tools, "Order status", calls);

            Assert.Contains(tools, t => t.Name == "GetOrderStatus");
            Assert.Contains(messages, m => m.Text == "Was my order shipped?");
            if (calls == 2)
                return new(ChatRole.Assistant, "Which order?");
            Assert.Contains(messages, m => m.Text == "10248");
            if (calls == 3)
                return new(ChatRole.Assistant, [new FunctionCallContent("status", "GetOrderStatus",
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);

            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>(), r => r.CallId == "status");
            return new(ChatRole.Assistant, result.Result!.ToString());
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var run = await InProcessExecution.OpenStreamingAsync(Build(client, repository), cancellationToken: timeout.Token);
        Assert.Equal("Which order?", await SupportHandoff.AskAsync(run, "Was my order shipped?", timeout.Token));
        Assert.Contains("Shipped", await SupportHandoff.AskAsync(run, "10248", timeout.Token));
        Assert.Equal(4, calls);
        Assert.Equal(1, repository.Reads);
    }

    [Fact]
    public async Task DeliveryReturnsToTriageForPolicyQuestions()
    {
        var calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            var tools = options!.Tools!;
            Assert.DoesNotContain(tools, t => t.Name == "CancelOrder");
            switch (++calls)
            {
                case 1:
                    return Transfer(tools, "Requested delivery", calls);
                case 2:
                    Assert.Contains(tools, t => t.Name == "GetRequestedDeliveryDate");
                    return new(ChatRole.Assistant, "Which order?");
                case 3:
                    Assert.Single(tools, t => t.Name.StartsWith("handoff_to_"));
                    return Transfer(tools, "Route a change", calls);
                case 4:
                    return Transfer(tools, "Cancellation policies", calls);
                default:
                    Assert.Single(tools);
                    Assert.Contains(messages, m => m.Text == "What is the cancellation policy?");
                    return new(ChatRole.Assistant, "No policy references available.");
            }
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var run = await InProcessExecution.OpenStreamingAsync(Build(client, new()), cancellationToken: timeout.Token);
        Assert.Equal("Which order?", await SupportHandoff.AskAsync(run, "Requested delivery date?", timeout.Token));
        Assert.Equal("No policy references available.",
            await SupportHandoff.AskAsync(run, "What is the cancellation policy?", timeout.Token));
        Assert.Equal(5, calls);
    }

    [Fact]
    public async Task StopsRepeatedTransfers()
    {
        var calls = 0;
        using var client = new ScriptedClient((options, _) =>
            Transfer(options!.Tools!, ++calls % 2 == 1 ? "Order status" : "Route a change", calls));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var run = await InProcessExecution.OpenStreamingAsync(Build(client, new()), cancellationToken: timeout.Token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SupportHandoff.AskAsync(run, "Order status?", timeout.Token));
        Assert.Equal("Handoff step limit exceeded.", error.Message);
    }

    private static Workflow Build(IChatClient client, AgentTests.Repository repository)
        => SupportHandoff.Build(AgentTests.CreateFactory(client, new OrderTools(new OrderService(repository)), AgentTests.Conversation()));

    private static ChatMessage Transfer(IList<AITool> tools, string description, int call)
    {
        var target = Assert.Single(tools, t => t.Description.Contains(description));
        return new(ChatRole.Assistant, [new FunctionCallContent($"route{call}", target.Name, new Dictionary<string, object?>())]);
    }
}
