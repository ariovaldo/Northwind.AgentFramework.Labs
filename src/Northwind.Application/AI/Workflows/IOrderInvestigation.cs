namespace Northwind.Application.AI.Workflows;

// Coordinates an order investigation based on the customer's question.
public interface IOrderInvestigation
{
    // Investigates the question and reports how often the plan changed.
    Task<InvestigationResult?> AskAsync(int orderId, string question, CancellationToken cancellationToken);
}

// Records the available answer and the number of plan revisions.
public sealed record InvestigationResult(string? Answer, int Replans)
{
    // Indicates that no answer is ready for publication.
    public bool RequiresReview => Answer is null;
}
