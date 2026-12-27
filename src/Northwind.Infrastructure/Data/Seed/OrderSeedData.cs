using Northwind.Domain.Orders;

namespace Northwind.Infrastructure.Data.Seed;

// Supplies the initial orders used in the examples.
internal static class OrderSeedData
{
    internal static readonly Order[] Orders =
    [
        new(10248, 1, 5, new(2026, 1, 2), new(2026, 1, 16), new(2026, 1, 5)),
        new(10249, 2, 6, new(2026, 1, 3), new(2026, 1, 17)),
        new(10250, 3, 5, new(2026, 1, 4), new(2026, 1, 18), new(2026, 1, 8)),
        new(10251, 4, 6, new(2026, 1, 5), new(2026, 1, 19)),
        new(10252, 5, 5, new(2026, 1, 6), new(2026, 1, 20))
    ];
}
