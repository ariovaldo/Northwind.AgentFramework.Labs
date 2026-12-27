namespace Northwind.Api.Contracts.Support;

// Pairs cancellation guidance with the order it applies to.
public sealed record CancellationInquiryResponse(int OrderId, string Answer);
