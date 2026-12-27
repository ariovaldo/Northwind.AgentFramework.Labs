namespace Northwind.Infrastructure.AI.Configuration;

// Specifies the Ollama server, model and request timeout.
public sealed class OllamaOptions
{
    // Identifies the provider's configuration section.
    public const string SectionName = "AI:Ollama";

    public required string Endpoint { get; init; }

    public required string ModelName { get; init; }

    public int TimeoutSeconds { get; init; }
}
