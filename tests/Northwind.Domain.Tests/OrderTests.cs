using Northwind.Domain.Orders;

public class OrderTests
{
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
