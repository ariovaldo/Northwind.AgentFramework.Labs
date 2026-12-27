using Northwind.Domain.Orders;

namespace Northwind.Application.Orders;

// Exposes order status and dates outside the domain layer.
public sealed record OrderDetailsDto(
    int OrderId, OrderStatus Status, DateTime OrderDate,
    DateTime RequestedDeliveryDate, DateTime? ShippedDate);
