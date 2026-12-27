using Northwind.Domain.Orders;

namespace Northwind.Application.Orders;

// Applies order rules and coordinates repository operations.
public sealed class OrderService(IOrderRepository orderRepository)
{
    // Returns null for a missing order and false if cancellation was rejected or could not be saved.
    public async Task<bool?> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        if (order is null)
            return null;

        return order.TryCancel(DateTime.UtcNow) &&
            await orderRepository.SaveCancellationAsync(order, cancellationToken);
    }

    // Gets the order status or returns null for a missing order.
    public async Task<OrderStatus?> GetOrderStatusAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order?.GetStatus();
    }

    // Gets the requested delivery date or returns null for a missing order.
    public async Task<DateTime?> GetRequestedDeliveryDateAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order?.RequiredDate;
    }

    // Gets the order details or returns null for a missing order.
    public async Task<OrderDetailsDto?> GetOrderDetailsAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order is null ? null : 
            new OrderDetailsDto(order.Id, order.GetStatus(), order.OrderDate, order.RequiredDate, order.ShippedDate);
    }
}
