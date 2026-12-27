using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.AI.Workflows;
using static Northwind.Infrastructure.AI.Workflows.CancellationSupportWorkflow;

// Checks which order and policy data reach the support agent.
public class CancellationSupportWorkflowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SupportAgentReceivesOnlyTheCurrentOrderAndPolicyResults(bool native)
    {
        var orders = new OrderService(new AgentTests.Repository());
        var prompts = new List<string>();
        using var client = new ScriptedClient((_, messages) =>
        {
            prompts.Add(Assert.Single(messages, m => m.Role == ChatRole.User).Text);
            return new(ChatRole.Assistant, "Support answer");
        });
        var agent = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation())
            .CreateCancellationSupportAgent();
        var searches = 0;
        Task<IReadOnlyList<PolicyMatch>> Search(string question, int top, CancellationToken token) => ++searches switch
        {
            1 => Task.FromResult<IReadOnlyList<PolicyMatch>>(
                [new("cancellation.md", "Pending orders", "Confirm first.", 1)]),
            2 => Task.FromResult<IReadOnlyList<PolicyMatch>>([]),
            _ => throw new HttpRequestException()
        };
        var workflow = native
            ? NativeCancellationSupportWorkflow.Build(orders, Search, agent)
            : Build(orders, Search, agent);

        foreach (var id in new[] { 10249, 10248, 99999 })
        {
            await using var run = await InProcessExecution.Concurrent.RunAsync(workflow, id);
            Assert.Empty(run.OutgoingEvents.OfType<ExecutorFailedEvent>());
            if (native)
            {
                Assert.Equal("Support answer", Assert.Single(run.OutgoingEvents.OfType<AgentResponseEvent>()).Response.Text);
            }
            else
            {
                Assert.Equal("Support answer", Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>()).Data);
            }
            Assert.Contains($"order {id}?", prompts[^1]);
        }

        Assert.Equal(3, searches);
        Assert.Equal(3, prompts.Count);
        Assert.Contains("Pending. Cancellation requires confirmation.", prompts[0]);
        Assert.Contains("[cancellation.md] Pending orders: Confirm first.", prompts[0]);
        Assert.Contains("Shipped. Cancellation is not allowed.", prompts[1]);
        Assert.Contains("No matching policies found.", prompts[1]);
        Assert.Contains("Order not found.", prompts[2]);
        Assert.Contains("Policy search unavailable.", prompts[2]);
    }
}
