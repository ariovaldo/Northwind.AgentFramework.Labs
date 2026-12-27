namespace Northwind.Application.AI.Agents;

// Carries the session ID and any reply text, structured result or approval requests.
public sealed record SupportReply(Guid SessionId, string Answer, CustomerSupportResponse? Result = null,
    ToolApproval[]? Approvals = null);

// Defines how to start or continue a support conversation.
public interface ISupportInquiry
{
    // Starts or continues a conversation and returns null for an unknown session.
    Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);
}

// Supports text and structured replies and resumes tool calls after approval decisions.
public interface ICustomerSupportAgent : ISupportInquiry
{
    // Resumes the session with decisions for pending tool calls.
    Task<SupportReply?> DecideAsync(Guid sessionId, ApprovalDecision[] decisions, CancellationToken cancellationToken);

    // Streams assistant text and returns session information at the end of the turn.
    IAsyncEnumerable<SupportReply> StreamAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);

    // Requests a typed answer or the approvals needed to complete it.
    Task<StructuredSupportReply?> AskStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);

    // Streams reply fragments and returns the validated result at the end of the turn.
    IAsyncEnumerable<SupportReply> StreamStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default);
}
