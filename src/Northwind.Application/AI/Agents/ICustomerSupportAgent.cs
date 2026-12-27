namespace Northwind.Application.AI.Agents;

public sealed record SupportReply(Guid SessionId, string Answer, CustomerSupportResponse? Result = null,
    ToolApproval[]? Approvals = null);

public interface ICustomerSupportAgent
{
    Task<SupportReply?> DecideAsync(Guid sessionId, ApprovalDecision[] decisions, CancellationToken cancellationToken);

    Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);

    IAsyncEnumerable<SupportReply> StreamAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);

    Task<StructuredSupportReply?> AskStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);

    IAsyncEnumerable<SupportReply> StreamStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);
}
