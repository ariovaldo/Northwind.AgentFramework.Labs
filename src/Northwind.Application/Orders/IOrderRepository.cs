using Northwind.Domain.Orders;

namespace Northwind.Application.Orders;

// Defines order retrieval and conditional cancellation updates.
public interface IOrderRepository
{
    // Returns true only if the cancellation was saved while the order was still pending.
    Task<bool> SaveCancellationAsync(Order order, CancellationToken cancellationToken = default);

    // Finds an order by ID or returns null if it does not exist.
    Task<Order?> GetByIdAsync(
        int orderId,
        CancellationToken cancellationToken = default);
}
