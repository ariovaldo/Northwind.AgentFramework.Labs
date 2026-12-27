using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.4 - Conditional workflows select guidance based on order status.
internal static class CancellationInquiryWorkflow
{
    // Builds the conditional branches for each order status.
    public static Workflow Build(OrderService orders)
    {
        var lookup = OrderLookup.Bind(orders);
        var pending = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, string>(
            order => $"Order {order.OrderId} is pending. Cancellation requires confirmation.", "ExplainConfirmation");
        var shipped = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, string>(
            order => $"Order {order.OrderId} has shipped and cannot be cancelled.", "ExplainShipment");
        var cancelled = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, string>(
            order => $"Order {order.OrderId} is already cancelled.", "ReportCancellation");
        var missing = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, string>(
            order => $"Order {order.OrderId} not found", "ReportMissingOrder");

        return new WorkflowBuilder(lookup)
            .AddEdge<OrderLookup>(lookup, pending, result => result?.Details?.Status == OrderStatus.Pending)
            .AddEdge<OrderLookup>(lookup, shipped, result => result?.Details?.Status == OrderStatus.Shipped)
            .AddEdge<OrderLookup>(lookup, cancelled, result => result?.Details?.Status == OrderStatus.Cancelled)
            .AddEdge<OrderLookup>(lookup, missing, result => result is { Details: null })
            .WithOutputFrom(pending, shipped, cancelled, missing)
            .Build();
    }
}
