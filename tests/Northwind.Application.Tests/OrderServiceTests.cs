using Northwind.Application.Orders;
using Northwind.Domain.Orders;

// Tests order mapping, missing orders and cancellation token propagation.
public class OrderServiceTests
{
    private static readonly DateTime Day = new(2026, 1, 1);
    private readonly OrderService service = new(new Repository());

    private sealed class Repository : IOrderRepository
    {
        public Task<bool> SaveCancellationAsync(Order order, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(orderId == 1 ? new Order(1, 2, 3, Day, Day.AddDays(3), Day.AddDays(2)) : null);
        }
    }

    [Fact]
    public async Task MapsDatesAndStatus()
    {
        Assert.Equal(OrderStatus.Shipped, await service.GetOrderStatusAsync(1));
        Assert.Equal(Day.AddDays(3), await service.GetRequestedDeliveryDateAsync(1));
        Assert.Equal(new OrderDetailsDto(1, OrderStatus.Shipped, Day, Day.AddDays(3), Day.AddDays(2)),
            await service.GetOrderDetailsAsync(1));
    }

    [Fact]
    public async Task MissingOrderReturnsNull()
    {
        Assert.Null(await service.GetOrderStatusAsync(2));
        Assert.Null(await service.GetRequestedDeliveryDateAsync(2));
        Assert.Null(await service.GetOrderDetailsAsync(2));
    }

    [Fact]
    public async Task PassesCancellation()
        => await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetOrderDetailsAsync(1, new CancellationToken(true)));
}
