using System.ComponentModel;

namespace Northwind.Application.AI.Agents;

public sealed record CustomerSupportResponse(
    [property: Description("Conversational answer to the customer.")]
    string Message,
    [property: Description("Use GetOrderDetails for each order. Include only orders found by the tool. Otherwise return [].")]
    SupportOrder[] Orders,
    [property: Description("Optional questions the customer could ask next. Return [] when unnecessary.")]
    string[] FollowUpSuggestions);

public sealed record SupportOrder(int OrderId, string Status, DateOnly RequestedDeliveryDate);

public sealed record StructuredSupportReply(Guid SessionId, CustomerSupportResponse Answer);
