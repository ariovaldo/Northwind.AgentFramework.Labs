namespace Northwind.Api.Contracts.Support;

public sealed record AskSupportResponse(
    Guid SessionId,
    string Answer);
