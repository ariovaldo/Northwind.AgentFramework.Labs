using Microsoft.EntityFrameworkCore;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.Data;

namespace Northwind.Infrastructure.Orders;

// Reads orders without tracking and saves cancellations conditionally through EF Core.
internal sealed class OrderRepository(NorthwindDbContext dbContext) : IOrderRepository
{
    // Returns true only if the cancellation was saved while the order was still pending.
    public async Task<bool> SaveCancellationAsync(Order order, CancellationToken cancellationToken = default)
    {
        if (order.CancelledDate is null)
            return false;

        // The order may have shipped since the lookup. Recheck its status in the update itself.
        var updated = await dbContext.Orders
            .Where(o => o.Id == order.Id && o.ShippedDate == null && o.CancelledDate == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.CancelledDate, order.CancelledDate),
                cancellationToken);
        return updated == 1;
    }

    // Finds an order by ID or returns null if it does not exist.
    public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        => dbContext.Orders
            .AsNoTracking()
            .SingleOrDefaultAsync(order => order.Id == orderId, cancellationToken);
}
