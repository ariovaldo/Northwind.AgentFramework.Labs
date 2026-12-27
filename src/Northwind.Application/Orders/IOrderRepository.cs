using Northwind.Domain.Orders;

namespace Northwind.Application.Orders;

public interface IOrderRepository
{
    Task<Order?> GetByIdAsync(
        int orderId,
        CancellationToken cancellationToken = default);
}
