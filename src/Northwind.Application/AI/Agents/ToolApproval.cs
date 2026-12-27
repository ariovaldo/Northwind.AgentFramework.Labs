namespace Northwind.Application.AI.Agents;

// Describes the function and arguments awaiting approval.
public sealed record ToolApproval(Guid ApprovalId, string FunctionName, IReadOnlyDictionary<string, object?> Arguments);

// Records the user's decision and optional reason for a tool call.
public sealed record ApprovalDecision(Guid ApprovalId, bool Approved, string? Reason = null);

// Distinguishes pending approvals from invalid, duplicate or expired decisions.
public enum ApprovalError { Pending, Unknown, Duplicate, Expired, Incomplete }

// Explains why the requested operation cannot proceed.
public sealed class ApprovalException(ApprovalError error) : Exception(error.ToString())
{
    // Gets the reason the approval could not be processed.
    public ApprovalError Error { get; } = error;
}
