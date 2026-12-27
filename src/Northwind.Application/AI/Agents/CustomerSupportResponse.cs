using System.ComponentModel;

namespace Northwind.Application.AI.Agents;

// Groups the assistant's message, referenced orders and follow-up suggestions.
public sealed record CustomerSupportResponse(
    [property: Description("Conversational answer to the customer.")]
    string Message,
    [property: Description("Use GetOrderDetails for each order. Include only orders found by the tool. Otherwise return [].")]
    SupportOrder[] Orders,
    [property: Description("Optional questions the customer could ask next. Return [] when unnecessary.")]
    string[] FollowUpSuggestions);

// Summarizes the status and requested delivery date of an order mentioned by the agent.
public sealed record SupportOrder(int OrderId, string Status, DateOnly RequestedDeliveryDate);

// Pairs the session ID with a typed answer or pending approval requests.
public sealed record StructuredSupportReply(Guid SessionId, CustomerSupportResponse? Answer,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ToolApproval[]? Approvals = null);
