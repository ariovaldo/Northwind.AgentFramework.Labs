using System.ComponentModel.DataAnnotations;

namespace Northwind.Api.Contracts.Support;

// Carries a message and an optional session ID for continuing a conversation.
public sealed record AskSupportRequest(
    [Required(ErrorMessage = "Message is required.")] 
    string Message,
    Guid? SessionId = null);
