using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.2 - Executors and edges connect order lookup to response formatting.
internal static class OrderDetailsWorkflow
{
    // Connects the shared order lookup to the details formatter.
    public static Workflow Build(OrderService orders)
    {
        static string FormatOrder(OrderLookup result)
        {
            if (result.Details is not { } order)
                return $"Order {result.OrderId} not found";

            return FormattableString.Invariant(
                $"Order {order.OrderId}: {order.Status}. Requested delivery date: {order.RequestedDeliveryDate:yyyy-MM-dd}.");
        }

        var lookup = OrderLookup.Bind(orders);
        var format = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, string>(FormatOrder, "FormatOrder");

        return new WorkflowBuilder(lookup)
            .AddEdge(lookup, format)
            .WithOutputFrom(format)
            .Build();
    }
}
