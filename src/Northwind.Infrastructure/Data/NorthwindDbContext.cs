using Microsoft.EntityFrameworkCore;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.Data.Configurations;

namespace Northwind.Infrastructure.Data;

// Manages the EF Core mappings for Northwind orders and documents.
internal sealed class NorthwindDbContext(DbContextOptions<NorthwindDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    // Applies persistence configurations to the context model.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new OrderConfiguration());
        if (Database.IsSqlServer())
            modelBuilder.ApplyConfiguration(new DocumentChunkConfiguration());
    }
}
