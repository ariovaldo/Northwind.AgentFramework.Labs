using Northwind.Domain.Orders;

namespace Northwind.Application.Orders;

public sealed class OrderService(IOrderRepository orderRepository)
{
    public async Task<OrderStatus?> GetOrderStatusAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order?.GetStatus();
    }

    public async Task<DateTime?> GetRequestedDeliveryDateAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order?.RequiredDate;
    }

    public async Task<OrderDetailsDto?> GetOrderDetailsAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order is null ? null : 
            new OrderDetailsDto(order.Id, order.GetStatus(), order.OrderDate, order.RequiredDate, order.ShippedDate);
    }
}
