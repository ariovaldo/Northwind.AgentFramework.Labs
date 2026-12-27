namespace Northwind.Application.AI.Workflows;

// Checks cancellation eligibility without changing the order.
public interface ICancellationInquiry
{
    // Explains whether the order can be cancelled without modifying it.
    Task<string> AskAsync(int orderId, CancellationToken cancellationToken);
}
