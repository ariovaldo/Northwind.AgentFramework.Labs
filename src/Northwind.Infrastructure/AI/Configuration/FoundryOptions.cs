namespace Northwind.Infrastructure.AI.Configuration;

// Specifies the Foundry endpoint and model deployment.
public sealed class FoundryOptions
{
    // Identifies the provider's configuration section.
    public const string SectionName = "AI:Foundry";

    public required string Endpoint { get; init; }

    // Names the Foundry deployment that handles requests.
    public required string Deployment { get; init; }
}
