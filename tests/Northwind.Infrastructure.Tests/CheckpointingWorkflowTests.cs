using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.AI.Workflows;

// Lesson 08.8 - Checkpointing.
public class CheckpointingWorkflowTests
{
    [Fact]
    public async Task ResumesAfterAgentTimeout()
    {
        var repository = new AgentTests.Repository();
        var orders = new OrderService(repository);
        var attempts = 0;
        using var client = new ScriptedClient((_, messages) =>
        {
            var prompt = Assert.Single(messages, m => m.Role == ChatRole.User).Text;
            Assert.Contains("10248", prompt);
            Assert.Contains("Shipped", prompt);
            if (++attempts == 1)
                throw new TimeoutException();

            return new(ChatRole.Assistant, "Order 10248 shipped.");
        });
        var agent = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation())
            .CreateCancellationSupportAgent();
        var workflow = new CheckpointingWorkflow(orders, agent, CheckpointManager.CreateInMemory());

        await using var original = await workflow.RunAsync(10248);
        var failure = Assert.Single(original.OutgoingEvents.OfType<ExecutorFailedEvent>());
        Assert.Equal("SupportAgent", failure.ExecutorId);
        Assert.IsType<TimeoutException>(failure.Data);
        Assert.Empty(original.OutgoingEvents.OfType<WorkflowOutputEvent>());

        await using var resumed = await workflow.ResumeAsync(original.Checkpoints[0]);

        Assert.Equal("SupportAgent", Assert.Single(resumed.OutgoingEvents.OfType<ExecutorInvokedEvent>()).ExecutorId);
        Assert.Equal("Order 10248 shipped.", Assert.Single(resumed.OutgoingEvents.OfType<WorkflowOutputEvent>()).Data);
        Assert.Equal(2, attempts);
        Assert.Equal(1, repository.Reads);
    }

    [Fact]
    public async Task LookupFailureLeavesNoOrderToResume()
    {
        var orders = new OrderService(new AgentTests.Repository { ReadFailure = new InvalidOperationException("Offline") });
        using var client = new ScriptedClient((_, _) => throw new InvalidOperationException("Unexpected call"));
        var agent = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation())
            .CreateCancellationSupportAgent();
        var workflow = new CheckpointingWorkflow(orders, agent, CheckpointManager.CreateInMemory());

        await using var run = await workflow.RunAsync(10248);

        Assert.Equal("GetOrder", Assert.Single(run.OutgoingEvents.OfType<ExecutorFailedEvent>()).ExecutorId);
        Assert.Single(run.OutgoingEvents.OfType<ExecutorInvokedEvent>());
        Assert.Empty(run.Checkpoints);
    }

    [Fact]
    public async Task ResumesFromDiskAfterReopeningStore()
    {
        var repository = new AgentTests.Repository();
        var orders = new OrderService(repository);
        using var client = new ScriptedClient((_, _) => throw new TimeoutException());
        var agent = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation())
            .CreateCancellationSupportAgent();
        var directory = Directory.CreateTempSubdirectory("Northwind-");
        try
        {
            string sessionId, checkpointId;
            using (var store = new FileSystemJsonCheckpointStore(directory))
            {
                var workflow = new CheckpointingWorkflow(orders, agent, CheckpointManager.CreateJson(store));
                await using var run = await workflow.RunAsync(10248);
                Assert.IsType<TimeoutException>(Assert.Single(run.OutgoingEvents.OfType<ExecutorFailedEvent>()).Data);
                sessionId = run.Checkpoints[0].SessionId;
                checkpointId = run.Checkpoints[0].CheckpointId;
            }

            using var nextClient = new ScriptedClient((_, messages) =>
            {
                var prompt = Assert.Single(messages, m => m.Role == ChatRole.User).Text;
                Assert.Contains("10248", prompt);
                Assert.Contains("Shipped", prompt);
                return new(ChatRole.Assistant, "Order 10248 shipped.");
            });
            var nextAgent = AgentTests.CreateFactory(nextClient, new OrderTools(orders), AgentTests.Conversation())
                .CreateCancellationSupportAgent();
            using var reopened = new FileSystemJsonCheckpointStore(directory);
            var next = new CheckpointingWorkflow(orders, nextAgent, CheckpointManager.CreateJson(reopened));
            await using var resumed = await next.ResumeAsync(new CheckpointInfo(sessionId, checkpointId));

            Assert.Equal("Order 10248 shipped.", Assert.Single(resumed.OutgoingEvents.OfType<WorkflowOutputEvent>()).Data);
            Assert.Equal(1, repository.Reads);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ResumesAfterLookupWithoutReadingOrderAgain()
    {
        var repository = new AgentTests.Repository();
        var orders = new OrderService(repository);
        var manager = CheckpointManager.CreateInMemory();

        await using var original = await InProcessExecution.RunAsync(DeliverySupportWorkflow.Build(orders), 10248, manager);
        var expected = Assert.Single(original.OutgoingEvents.OfType<WorkflowOutputEvent>());
        var afterLookup = original.Checkpoints[0];

        await using var resumed = await InProcessExecution.ResumeAsync(
            DeliverySupportWorkflow.Build(orders), afterLookup, manager);

        var steps = resumed.OutgoingEvents.OfType<ExecutorInvokedEvent>().Select(e => e.ExecutorId);
        Assert.Equal(new[] { "PrepareDelivery", "Reply" }, steps);
        Assert.Equal(1, repository.Reads);
        Assert.Equal(expected.Data, Assert.Single(resumed.OutgoingEvents.OfType<WorkflowOutputEvent>()).Data);
    }
}
