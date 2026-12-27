using Northwind.Domain.Orders;

// Tests order date constraints and the rules for cancelling a pending order only once.
public class OrderTests
{
    [Fact]
    public void OnlyPendingOrdersCanBeCancelledOnce()
    {
        var day = new DateTime(2026, 1, 1);
        var order = new Order(1, 2, 3, day, day);
        Assert.False(order.TryCancel(day.AddDays(-1)));
        Assert.True(order.TryCancel(day));
        Assert.Equal(OrderStatus.Cancelled, order.GetStatus());
        Assert.False(order.TryCancel(day.AddDays(1)));
        Assert.Equal(day, order.CancelledDate);
        Assert.False(new Order(2, 2, 3, day, day, day).TryCancel(day));
    }

    [Theory]
    [InlineData(true, OrderStatus.Shipped)]
    [InlineData(false, OrderStatus.Pending)]
    public void ShippingDeterminesStatus(bool shipped, OrderStatus expected)
    {
        var date = new DateTime(2026, 1, 1);
        Assert.Equal(expected, new Order(1, 2, 3, date, date, shipped ? date : null).GetStatus());
    }

    [Fact]
    public void RejectsShippingBeforeOrder()
        => Assert.Throws<ArgumentException>(() => new Order(1, 2, 3, DateTime.MaxValue, DateTime.MaxValue, DateTime.MinValue));
}
