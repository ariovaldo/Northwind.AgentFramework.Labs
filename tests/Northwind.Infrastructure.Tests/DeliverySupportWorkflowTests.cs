using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Workflows;

// Tests step ordering and workflow termination when lookup fails.
public class DeliverySupportWorkflowTests
{
    [Fact]
    public async Task StopsWhenLookupFails()
    {
        var repository = new AgentTests.Repository { ReadFailure = new InvalidOperationException("Offline") };
        var workflow = DeliverySupportWorkflow.Build(new OrderService(repository));

        await using var run = await InProcessExecution.RunAsync(workflow, 10248);

        Assert.Equal("GetOrder", Assert.Single(run.OutgoingEvents.OfType<ExecutorFailedEvent>()).ExecutorId);
        Assert.Single(run.OutgoingEvents.OfType<ExecutorInvokedEvent>());
        Assert.Empty(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
    }

    [Theory]
    [InlineData(10248, "Order 10248: Shipped on 2026-01-05. Delivery is unconfirmed. " +
        "Requested delivery date: 2026-01-16 (not guaranteed).")]
    [InlineData(10249, "Order 10249: No shipment recorded. Requested delivery date: 2026-01-17 (not guaranteed).")]
    [InlineData(99999, "Order 99999 not found")]
    public async Task RunsAllStepsInOrder(int orderId, string expected)
    {
        var repository = new AgentTests.Repository();
        var workflow = DeliverySupportWorkflow.Build(new OrderService(repository));

        await using var run = await InProcessExecution.RunAsync(workflow, orderId);

        var steps = run.OutgoingEvents.OfType<ExecutorInvokedEvent>().Select(e => e.ExecutorId);
        Assert.Equal(new[] { "GetOrder", "PrepareDelivery", "Reply" }, steps);
        Assert.Equal(1, repository.Reads);
        var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
        Assert.Equal(expected, output.Data);
    }
}
