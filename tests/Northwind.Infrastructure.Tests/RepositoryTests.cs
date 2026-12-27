using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Domain.Orders;
using Northwind.Infrastructure;
using Northwind.Infrastructure.Data;
using Northwind.Infrastructure.Orders;

// Tests migrations, untracked reads and protection against concurrent cancellations.
public class RepositoryTests
{
    [Fact]
    public async Task AppliesPendingMigrationsOnceAcrossStartups()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var services = new ServiceCollection()
            .AddDbContext<NorthwindDbContext>(options => options.UseSqlite(connection)
                // The migrations snapshot targets SQL Server.
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning)))
            .BuildServiceProvider();

        await services.ApplyMigrationsAsync();
        await services.ApplyMigrationsAsync();

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NorthwindDbContext>();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(5, await db.Orders.CountAsync(o => o.CancelledDate == null));
    }

    [Fact]
    public async Task StaleCancellationCannotOverwriteAnEarlierCancellation()
    {
        await using var db = new NorthwindDbContext(new DbContextOptionsBuilder<NorthwindDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        var repository = new OrderRepository(db);
        var first = Assert.IsType<Order>(await repository.GetByIdAsync(10249));
        var stale = Assert.IsType<Order>(await repository.GetByIdAsync(10249));
        Assert.True(first.TryCancel(first.OrderDate.AddDays(1)));
        Assert.True(stale.TryCancel(first.OrderDate.AddDays(2)));
        Assert.True(await repository.SaveCancellationAsync(first));
        Assert.False(await repository.SaveCancellationAsync(stale));
        Assert.Equal(first.CancelledDate, (await repository.GetByIdAsync(10249))!.CancelledDate);
    }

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
