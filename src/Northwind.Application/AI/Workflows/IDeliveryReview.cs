namespace Northwind.Application.AI.Workflows;

// Requires review before publishing a delivery answer.
public interface IDeliveryReview
{
    // Returns null for a missing order and releases an answer only after approval.
    Task<DeliveryReview?> AskAsync(int orderId, string question, CancellationToken cancellationToken);
}

// Contains the approved delivery answer, if available.
public sealed record DeliveryReview(string? Answer)
{
    // Indicates that no answer is ready for publication.
    public bool RequiresReview => Answer is null;
}
