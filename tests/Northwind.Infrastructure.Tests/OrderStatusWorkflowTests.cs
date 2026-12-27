using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Workflows;

// Verifies that the order is read only when the workflow runs.
public class OrderStatusWorkflowTests
{
    [Theory]
    [InlineData(10248, "Shipped")]
    [InlineData(10249, "Pending")]
    [InlineData(99999, "Order not found")]
    public async Task ReadsOrderOnlyWhenWorkflowRuns(int orderId, string expected)
    {
        var repository = new AgentTests.Repository();
        var workflow = OrderStatusWorkflow.Build(new OrderService(repository));
        Assert.Equal(0, repository.Reads);

        await using var run = await InProcessExecution.RunAsync(workflow, orderId);

        Assert.Equal(1, repository.Reads);
        var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
        Assert.Equal(expected, output.Data);
    }
}
