using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Workflows;

// Verifies that one lookup produces the order details reply.
public class OrderDetailsWorkflowTests
{
    [Theory]
    [InlineData(10248, "Order 10248: Shipped. Requested delivery date: 2026-01-16.")]
    [InlineData(10249, "Order 10249: Pending. Requested delivery date: 2026-01-17.")]
    [InlineData(99999, "Order 99999 not found")]
    public async Task FormatsOneResponseFromOneLookup(int orderId, string expected)
    {
        var repository = new AgentTests.Repository();
        var workflow = OrderDetailsWorkflow.Build(new OrderService(repository));

        await using var run = await InProcessExecution.RunAsync(workflow, orderId);

        Assert.Equal(1, repository.Reads);
        var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
        Assert.Equal(expected, output.Data);
    }
}
