namespace Northwind.Domain.Orders;

// Enforces order state transitions based on shipping and cancellation dates.
public sealed class Order
{
    // Requires positive IDs and requested delivery and shipping dates on or after the order date.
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

    // Gets the customer's requested delivery date, which carries no delivery guarantee.
    public DateTime RequiredDate { get; private set; }

    public DateTime? ShippedDate { get; private set; }

    public DateTime? CancelledDate { get; private set; }

    // Cancels a pending order only if the cancellation date is on or after the order date.
    public bool TryCancel(DateTime cancelledDate)
    {
        if (GetStatus() != OrderStatus.Pending || cancelledDate < OrderDate)
            return false;

        CancelledDate = cancelledDate;
        return true;
    }

    // Derives status from the recorded dates, giving cancellation precedence.
    public OrderStatus GetStatus()
    {
        if (CancelledDate.HasValue)
            return OrderStatus.Cancelled;

        return ShippedDate.HasValue
            ? OrderStatus.Shipped
            : OrderStatus.Pending;
    }
}
