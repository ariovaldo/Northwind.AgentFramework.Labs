using System.ComponentModel.DataAnnotations;

namespace Northwind.Api.Contracts.Support;

public sealed record AskSupportRequest(
    [Required(ErrorMessage = "Message is required.")] string Message);
