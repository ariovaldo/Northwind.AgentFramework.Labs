using System.ComponentModel;
using System.Globalization;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Tools;

public sealed class OrderTools(OrderService orders)
{
    [Description("Returns Pending, Shipped or Order not found. Shipment does not confirm delivery.")]
    public async Task<string> GetOrderStatusAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
    {
        var status = await orders.GetOrderStatusAsync(orderId, cancellationToken);
        return status?.ToString() ?? "Order not found";
    }

    [Description("Returns requested delivery date (yyyy-MM-dd) or Order not found. Never an ETA or guarantee.")]
    public async Task<string> GetRequestedDeliveryDateAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
    {
        var date = await orders.GetRequestedDeliveryDateAsync(orderId, cancellationToken);
        return date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Order not found";
    }

    [Description("Returns order status and dates together, or null if missing. Requested delivery is unconfirmed.")]
    public Task<OrderDetailsDto?> GetOrderDetailsAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken = default)
        => orders.GetOrderDetailsAsync(orderId, cancellationToken);
}
