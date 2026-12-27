using Microsoft.EntityFrameworkCore;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.Data;
using Northwind.Infrastructure.Orders;

public class RepositoryTests
{
    [Fact]
    public async Task MapsSeedAndReadsWithoutTracking()
    {
        await using var db = new NorthwindDbContext(new DbContextOptionsBuilder<NorthwindDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        var repository = new OrderRepository(db);
        Assert.Equal(5, await db.Orders.CountAsync());
        foreach (var id in Enumerable.Range(10248, 5))
        {
            var order = Assert.IsType<Order>(await repository.GetByIdAsync(id));
            Assert.Equal(id is 10248 or 10250 ? OrderStatus.Shipped : OrderStatus.Pending, order.GetStatus());
            Assert.Equal(order.OrderDate.AddDays(14), order.RequiredDate);
        }
        Assert.Null(await repository.GetByIdAsync(999999));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
