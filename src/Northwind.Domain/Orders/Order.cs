namespace Northwind.Domain.Orders;

public sealed class Order
{
    public Order(int id, int customerId, int employeeId, DateTime orderDate,
        DateTime requiredDate, DateTime? shippedDate = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(customerId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(employeeId);
        if (requiredDate < orderDate || shippedDate < orderDate)
            throw new ArgumentException("Requested and shipping dates must follow or equal the order date.");

        Id = id;
        CustomerId = customerId;
        EmployeeId = employeeId;
        OrderDate = orderDate;
        RequiredDate = requiredDate;
        ShippedDate = shippedDate;
    }

    public int Id { get; private set; }

    public int CustomerId { get; private set; }

    public int EmployeeId { get; private set; }

    public DateTime OrderDate { get; private set; }

    public DateTime RequiredDate { get; private set; }

    public DateTime? ShippedDate { get; private set; }

    public OrderStatus GetStatus()
    {
        return ShippedDate.HasValue
            ? OrderStatus.Shipped
            : OrderStatus.Pending;
    }
}
