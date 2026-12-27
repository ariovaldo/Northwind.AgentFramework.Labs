using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.3 - Sequential workflows prepare delivery facts before drafting the answer.
internal static class DeliverySupportWorkflow
{
    // Groups the facts used to draft the delivery answer.
    private sealed record DeliveryFacts(int OrderId, DateTime? RequestedDate, DateTime? ShippedDate);

    // Connects order lookup, delivery data preparation and response formatting.
    public static Workflow Build(OrderService orders)
    {
        static DeliveryFacts PrepareDelivery(OrderLookup result)
            => new(result.OrderId, result.Details?.RequestedDeliveryDate, result.Details?.ShippedDate);

        static string Reply(DeliveryFacts facts)
        {
            if (facts.RequestedDate is not { } requested)
                return $"Order {facts.OrderId} not found";

            var shipment = facts.ShippedDate is { } shipped
                ? FormattableString.Invariant($"Shipped on {shipped:yyyy-MM-dd}. Delivery is unconfirmed.")
                : "No shipment recorded.";
            return FormattableString.Invariant(
                $"Order {facts.OrderId}: {shipment} Requested delivery date: {requested:yyyy-MM-dd} (not guaranteed).");
        }

        var lookup = OrderLookup.Bind(orders);
        var prepare = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, DeliveryFacts>(PrepareDelivery, "PrepareDelivery");
        var reply = ExecutorBindingExtensions.BindAsExecutor<DeliveryFacts, string>(Reply, "Reply");

        return new WorkflowBuilder(lookup)
            .AddEdge(lookup, prepare)
            .AddEdge(prepare, reply)
            .WithOutputFrom(reply)
            .Build();
    }
}
