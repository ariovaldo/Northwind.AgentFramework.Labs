using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Northwind.Infrastructure.Data;

namespace Northwind.Infrastructure.AI.Knowledge;

// Pairs a matching excerpt with its source and similarity score.
public sealed record PolicyMatch(string DocumentId, string Context, string Content, double Similarity);

// Indexes policies in SQL Server and retrieves sections by vector similarity.
public sealed class PolicyIngestion(string connectionString, IEmbeddingGenerator<string, Embedding<float>> generator)
{
    private readonly DbContextOptions<NorthwindDbContext> options =
        new DbContextOptionsBuilder<NorthwindDbContext>().UseSqlServer(connectionString).Options;
    private readonly Lazy<PolicyReader> reader = new(() => new PolicyReader());

    // Replaces all sections of a file in a single transaction.
    public async Task IndexAsync(FileInfo file, CancellationToken cancellationToken = default)
    {
        var records = await PrepareAsync(file, cancellationToken);
        await using var db = new NorthwindDbContext(options);
        // The transaction preserves the previous index if saving the new sections fails.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Set<DocumentChunk>().Where(c => c.DocumentId == file.Name).ExecuteDeleteAsync(cancellationToken);
        db.AddRange(records);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // Generates and validates one vector per section before accessing the database.
    internal async Task<DocumentChunk[]> PrepareAsync(FileInfo file, CancellationToken cancellationToken)
    {
        var sections = await reader.Value.ReadAsync(file, cancellationToken);
        var chunks = await sections.ToListAsync(cancellationToken);
        if (chunks.Count == 0)
            throw new InvalidDataException($"No sections found in {file.Name}.");

        var embeddings = await generator.GenerateAsync(chunks.Select(c => c.Content), cancellationToken: cancellationToken);
        if (embeddings.Count != chunks.Count)
            throw new InvalidDataException("Expected one embedding per section.");

        return chunks.Select((chunk, index) => new DocumentChunk
        {
            DocumentId = file.Name,
            Position = index + 1,
            Context = chunk.Context ?? string.Empty,
            Content = chunk.Content,
            Embedding = ToVector(embeddings[index].Vector)
        }).ToArray();
    }

    // Finds the sections closest to the question vector.
    public async Task<IReadOnlyList<PolicyMatch>> SearchAsync(
        string question, int top, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(top);
        var vector = ToVector(await generator.GenerateVectorAsync(question, cancellationToken: cancellationToken));
        await using var db = new NorthwindDbContext(options);
        return await Query(db, vector, top).ToListAsync(cancellationToken);
    }

    // Builds a cosine distance query for SQL Server.
    internal static IQueryable<PolicyMatch> Query(NorthwindDbContext db, SqlVector<float> vector, int top)
        => db.Set<DocumentChunk>()
            .OrderBy(c => EF.Functions.VectorDistance("cosine", c.Embedding, vector))
            .ThenBy(c => c.DocumentId)
            .ThenBy(c => c.Position)
            .Take(top)
            .Select(c => new PolicyMatch(c.DocumentId, c.Context, c.Content,
                1d - EF.Functions.VectorDistance("cosine", c.Embedding, vector)));

    // Checks the vector dimensions before converting to the SQL Server format.
    private static SqlVector<float> ToVector(ReadOnlyMemory<float> vector)
        => vector.Length == DocumentChunk.Dimensions
            ? new SqlVector<float>(vector)
            : throw new InvalidDataException($"Expected {DocumentChunk.Dimensions} dimensions, received {vector.Length}.");
}
