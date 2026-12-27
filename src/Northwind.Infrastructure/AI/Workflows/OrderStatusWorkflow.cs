using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.1 - Workflow fundamentals cover order status lookup.
internal static class OrderStatusWorkflow
{
    // Builds a workflow that returns the order status or a missing order message.
    public static Workflow Build(OrderService orders)
    {
        async ValueTask<string> GetOrderStatusAsync(int orderId, CancellationToken cancellationToken)
        {
            var status = await orders.GetOrderStatusAsync(orderId, cancellationToken);
            return status?.ToString() ?? "Order not found";
        }

        var lookup = ExecutorBindingExtensions.BindAsExecutor<int, string>(GetOrderStatusAsync, "GetOrderStatus");
        return new WorkflowBuilder(lookup)
            .WithOutputFrom(lookup)
            .Build();
    }
}
