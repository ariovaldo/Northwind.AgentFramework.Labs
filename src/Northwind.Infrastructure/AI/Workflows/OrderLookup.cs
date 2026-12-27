using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.2 - Order workflows share a lookup executor.
internal sealed record OrderLookup(int OrderId, OrderDetailsDto? Details)
{
    // Creates an executor that fetches the order when the workflow runs.
    public static ExecutorBinding Bind(OrderService orders)
    {
        async ValueTask<OrderLookup> GetOrderAsync(int orderId, CancellationToken cancellationToken)
        {
            var details = await orders.GetOrderDetailsAsync(orderId, cancellationToken);
            return new OrderLookup(orderId, details);
        }

        return ExecutorBindingExtensions.BindAsExecutor<int, OrderLookup>(GetOrderAsync, "GetOrder");
    }
}
