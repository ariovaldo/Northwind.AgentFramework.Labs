using System.ComponentModel.DataAnnotations;

namespace Northwind.Api.Contracts.Support;

// Pairs an order ID with a delivery question.
public sealed record DeliveryReviewRequest(
    [Range(1, int.MaxValue)] int OrderId,
    [Required, StringLength(1000)] string Question);
