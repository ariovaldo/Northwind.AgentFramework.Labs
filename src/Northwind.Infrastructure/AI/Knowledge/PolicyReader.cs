using Microsoft.Extensions.DataIngestion;
using Microsoft.ML.Tokenizers;

namespace Northwind.Infrastructure.AI.Knowledge;

// Splits Markdown documents into sections by heading.
internal sealed class PolicyReader
{
    private readonly MarkdownReader reader = new();
    private readonly HeaderChunker chunker = new(new(TiktokenTokenizer.CreateForEncoding("o200k_base"))
    {
        MaxTokensPerChunk = 128,
        OverlapTokens = 0
    });

    // Reads document sections while preserving their heading context.
    public async Task<IAsyncEnumerable<IngestionChunk<string>>> ReadAsync(FileInfo file, CancellationToken cancellationToken)
    {
        var document = await reader.ReadAsync(file, file.Name, "text/markdown", cancellationToken);
        return chunker.ProcessAsync(document, cancellationToken);
    }
}
