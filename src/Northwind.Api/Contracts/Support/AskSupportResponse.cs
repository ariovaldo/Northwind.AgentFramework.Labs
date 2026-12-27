using System.Text.Json.Serialization;
using Northwind.Application.AI.Agents;

namespace Northwind.Api.Contracts.Support;

// Returns the session ID with the answer or pending approval requests.
public sealed record AskSupportResponse(
    Guid SessionId,
    string? Answer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ToolApproval[]? Approvals = null);
