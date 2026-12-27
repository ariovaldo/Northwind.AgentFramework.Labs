using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Northwind.Api.Contracts.Support;

// Groups the decisions needed to resume a support session.
public sealed record ApprovalRequest(Guid SessionId, [Required, MinLength(1)] DecisionRequest[] Decisions);

// Identifies a tool call and requires an explicit approval or rejection.
public sealed record DecisionRequest(Guid ApprovalId, [property: JsonRequired] bool Approved, string? Reason = null);
