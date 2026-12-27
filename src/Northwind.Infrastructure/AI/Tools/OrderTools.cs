using System.ComponentModel;
using System.Globalization;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Tools;

// Exposes application order operations as agent tools.
public sealed class OrderTools(OrderService orders)
{
    // Converts the cancellation outcome into a message for the agent.
    [Description("Cancels a pending order only when explicitly requested. Requires human approval.")]
    public async Task<string> CancelOrderAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
        => await orders.CancelOrderAsync(orderId, cancellationToken) switch
        {
            true => "Order cancelled",
            false => "Order cannot be cancelled",
            null => "Order not found"
        };

    // Reports the order status or indicates that the order was not found.
    [Description("Returns Pending, Shipped, Cancelled or Order not found. Shipment does not confirm delivery.")]
    public async Task<string> GetOrderStatusAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
    {
        var status = await orders.GetOrderStatusAsync(orderId, cancellationToken);
        return status?.ToString() ?? "Order not found";
    }

    // Formats the requested delivery date as yyyy-MM-dd or reports a missing order.
    [Description("Returns requested delivery date (yyyy-MM-dd) or Order not found. Never an ETA or guarantee.")]
    public async Task<string> GetRequestedDeliveryDateAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
    {
        var date = await orders.GetRequestedDeliveryDateAsync(orderId, cancellationToken);
        return date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Order not found";
    }

    // Gets the order details or returns null for a missing order.
    [Description("Returns order status and dates together, or null if missing. Requested delivery is unconfirmed.")]
    public Task<OrderDetailsDto?> GetOrderDetailsAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
        => orders.GetOrderDetailsAsync(orderId, cancellationToken);
}
