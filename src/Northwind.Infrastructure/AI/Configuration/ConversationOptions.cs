namespace Northwind.Infrastructure.AI.Configuration;

// Controls how conversation history is retained between turns.
public sealed class ConversationOptions
{
    // Selects the message history retention strategy.
    public required string HistoryStrategy { get; set; }

    // Limits the number of messages retained when reducing history.
    public int MaxMessages { get; init; } = 10;
}