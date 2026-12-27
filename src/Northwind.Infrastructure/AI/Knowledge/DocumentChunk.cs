using Microsoft.Data.SqlTypes;

namespace Northwind.Infrastructure.AI.Knowledge;

// Represents a policy section indexed for vector search.
internal sealed class DocumentChunk
{
    // Specifies the required number of components in each stored vector.
    public const int Dimensions = 1024;

    // Identifies the source file by name.
    public required string DocumentId { get; init; }
    // Locates the section within the source document.
    public int Position { get; init; }
    // Provides the heading context for the section.
    public required string Context { get; init; }
    // Contains the section text used for policy searches.
    public required string Content { get; init; }
    // Represents the section content as a vector.
    public required SqlVector<float> Embedding { get; init; }
}
