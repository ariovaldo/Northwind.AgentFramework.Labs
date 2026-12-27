using Microsoft.Agents.AI.Workflows;
using Microsoft.EntityFrameworkCore;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Workflows;
using Northwind.Infrastructure.Data;
using Northwind.Infrastructure.Orders;

// Checks cancellation guidance for each order status.
public class CancellationInquiryWorkflowTests
{
    [Theory]
    [InlineData(10249, "ExplainConfirmation", "Order 10249 is pending. Cancellation requires confirmation.")]
    [InlineData(10248, "ExplainShipment", "Order 10248 has shipped and cannot be cancelled.")]
    [InlineData(10251, "ReportCancellation", "Order 10251 is already cancelled.")]
    [InlineData(99999, "ReportMissingOrder", "Order 99999 not found")]
    public async Task InvokesOnlyTheMatchingReplyWithoutChangingTheOrder(int orderId, string route, string expected)
    {
        await using var db = new NorthwindDbContext(new DbContextOptionsBuilder<NorthwindDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        var orders = new OrderService(new OrderRepository(db));
        Assert.True(await orders.CancelOrderAsync(10251));
        var before = await orders.GetOrderDetailsAsync(orderId);
        var workflow = CancellationInquiryWorkflow.Build(orders);

        await using var run = await InProcessExecution.RunAsync(workflow, orderId);

        var steps = run.OutgoingEvents.OfType<ExecutorInvokedEvent>().Select(e => e.ExecutorId);
        Assert.Equal(new[] { "GetOrder", route }, steps);
        var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
        Assert.Equal(expected, output.Data);
        Assert.Equal(before, await orders.GetOrderDetailsAsync(orderId));
    }
}
