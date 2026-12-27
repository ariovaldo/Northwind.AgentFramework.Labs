using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.Data.Seed;

namespace Northwind.Infrastructure.Data.Configurations;

// Defines order mappings and seed data.
internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("Orders");
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.HasData(OrderSeedData.Orders);
    }
}
