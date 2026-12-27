using Microsoft.EntityFrameworkCore;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.Data;

namespace Northwind.Infrastructure.Orders;

internal sealed class OrderRepository(NorthwindDbContext dbContext) : IOrderRepository
{
    public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        => dbContext.Orders
            .AsNoTracking()
            .SingleOrDefaultAsync(order => order.Id == orderId, cancellationToken);
}
