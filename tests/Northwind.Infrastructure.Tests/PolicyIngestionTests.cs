using CommunityToolkit.VectorData.InMemory;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DataIngestion;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.Data;

// Tests document splitting, reindexing and SQL Server vector queries.
public class PolicyIngestionTests
{
    [Fact]
    public async Task ReadsAllPolicySectionsWithSourceAndHeading()
    {
        var reader = new PolicyReader();
        var folder = new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "Policies"));
        var sections = new List<IngestionChunk<string>>();

        foreach (var file in folder.EnumerateFiles("*.md"))
        {
            var chunks = await reader.ReadAsync(file, CancellationToken.None);
            sections.AddRange(await chunks.ToListAsync());
        }

        Assert.Equal(9, sections.Count);
        Assert.Equal(4, sections.Select(section => section.Document).Distinct().Count());
        var refund = Assert.Single(sections, section => section.Context?.Contains("Refund processing") == true);
        Assert.Contains("five business days", refund.Content);
    }

    [Fact]
    public async Task InMemoryReindexingReplacesRemovedSectionsAndKeepsOtherPolicies()
    {
        using var generator = new SimulatedGenerator();
        using var store = new InMemoryVectorStore(new() { EmbeddingGenerator = generator });
        var reader = new PolicyReader();
        using var writer = new VectorStoreWriter<string>(store, 2, new() { IncrementalIngestion = true });
        async Task IndexAsync(FileInfo source)
            => await writer.WriteAsync(await reader.ReadAsync(source, CancellationToken.None));

        await IndexAsync(new FileInfo(Path.Combine(AppContext.BaseDirectory, "Policies", "delivery.md")));
        var directory = Directory.CreateTempSubdirectory();
        var file = new FileInfo(Path.Combine(directory.FullName, "sample.md"));
        try
        {
            await File.WriteAllTextAsync(file.FullName, "# Returns\n\n30 days\n\n# Refund\n\n5 days");
            await IndexAsync(file);
            Assert.Equal(4, await writer.VectorStoreCollection.SearchAsync("refund", top: 10).CountAsync());

            await File.WriteAllTextAsync(file.FullName, "# Returns\n\n60 days");
            await IndexAsync(file);
            await IndexAsync(file);

            await File.WriteAllTextAsync(file.FullName, "");
            await Assert.ThrowsAsync<ArgumentException>(() => IndexAsync(file));

            var hits = await writer.VectorStoreCollection.SearchAsync("refund", top: 10).ToListAsync();
            Assert.Equal(3, hits.Count);
            var updated = Assert.Single(hits, hit => Equals(hit.Record["documentid"], file.Name));
            Assert.Contains("60 days", Assert.IsType<string>(updated.Record["content"]));
            Assert.Equal(2, hits.Count(hit => Equals(hit.Record["documentid"], "delivery.md")));
        }
        finally
        {
            file.Delete();
            directory.Delete();
        }
    }

    [Fact]
    public async Task PreparesSqlRecordsWithSourcePositionAndEmbedding()
    {
        using var generator = new SimulatedGenerator(1024);
        var ingestion = new PolicyIngestion("Server=unused", generator);
        var file = new FileInfo(Path.Combine(AppContext.BaseDirectory, "Policies", "returns.md"));

        var records = await ingestion.PrepareAsync(file, CancellationToken.None);

        Assert.Equal(3, generator.InputCount);
        Assert.Equal([1, 2, 3], records.Select(record => record.Position));
        Assert.All(records, record => Assert.Equal("returns.md", record.DocumentId));
        Assert.Contains("Refund processing", records[2].Context);
        Assert.Equal(1024, records[2].Embedding.Memory.Length);
        Assert.Equal(1f, records[2].Embedding.Memory.Span[0]);
    }

    [Fact]
    public async Task RejectsWrongDimensionsBeforeConnectingToSql()
    {
        using var generator = new SimulatedGenerator();
        var ingestion = new PolicyIngestion("Server=unused", generator);
        var file = new FileInfo(Path.Combine(AppContext.BaseDirectory, "Policies", "returns.md"));

        await Assert.ThrowsAsync<InvalidDataException>(() => ingestion.IndexAsync(file));
        await Assert.ThrowsAsync<InvalidDataException>(() => ingestion.SearchAsync("refund", 1));
    }

    [Fact]
    public void TranslatesCosineSearchToSqlServer()
    {
        using var db = new NorthwindDbContext(new DbContextOptionsBuilder<NorthwindDbContext>()
            .UseSqlServer("Server=unused").Options);
        var vector = new SqlVector<float>(new float[1024]);
        var sql = PolicyIngestion.Query(db, vector, 3).ToQueryString();

        Assert.Contains("[knowledge].[DocumentChunks]", sql);
        Assert.Contains("ORDER BY VECTOR_DISTANCE(", sql);
        Assert.Contains("cosine", sql);
        Assert.Contains("TOP(", sql);
    }

    private sealed class SimulatedGenerator(int dimensions = 2) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int InputCount { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var embeddings = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var text in values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                InputCount++;
                var vector = new float[dimensions];
                vector[text.Contains("refund", StringComparison.OrdinalIgnoreCase) ? 0 : 1] = 1;
                embeddings.Add(new Embedding<float>(vector));
            }

            return Task.FromResult(embeddings);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
