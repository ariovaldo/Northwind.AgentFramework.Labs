using Microsoft.EntityFrameworkCore;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.Data.Configurations;

namespace Northwind.Infrastructure.Data;

internal sealed class NorthwindDbContext(DbContextOptions<NorthwindDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyConfiguration(new OrderConfiguration());
}
