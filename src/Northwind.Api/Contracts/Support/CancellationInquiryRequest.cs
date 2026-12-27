using System.ComponentModel.DataAnnotations;

namespace Northwind.Api.Contracts.Support;

// Identifies the order to check for cancellation eligibility.
public sealed record CancellationInquiryRequest([Range(1, int.MaxValue)] int OrderId);
