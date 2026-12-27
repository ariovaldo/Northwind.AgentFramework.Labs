using CommunityToolkit.VectorData.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;

// Tests vector storage and ranking by similarity.
public class VectorStoreTests : IDisposable
{
    private const string Delivery = "Orders arrive within five business days.";
    private const string Tracking = "Track your shipment online.";
    private const string Returns = "Return products within 30 days.";
    private const string Question = "Where is my order?";
    private readonly SimulatedGenerator generator = new();
    private readonly InMemoryVectorStore store;
    private readonly VectorStoreCollection<int, PolicyRecord> policies;

    public VectorStoreTests()
    {
        store = new(new() { EmbeddingGenerator = generator });
        policies = store.GetCollection<int, PolicyRecord>("policies");
    }

    [Fact]
    public async Task StoresUpdatesAndDeletesByKey()
    {
        await policies.EnsureCollectionExistsAsync();
        await policies.UpsertAsync(new PolicyRecord { Id = 1, Content = Delivery });
        Assert.Equal(Delivery, (await policies.GetAsync(1))?.Content);

        await policies.UpsertAsync(new PolicyRecord { Id = 1, Content = Returns });
        Assert.Equal(Returns, (await policies.GetAsync(1))?.Content);
        Assert.Empty(await policies.SearchAsync(Question, top: 1,
            options: new() { ScoreThreshold = 0.9 }).ToListAsync());

        await policies.DeleteAsync(1);
        Assert.Null(await policies.GetAsync(1));
    }

    [Fact]
    public async Task GeneratesEmbeddingsForRecordAndQuery()
    {
        await policies.EnsureCollectionExistsAsync();
        await policies.UpsertAsync(new PolicyRecord { Id = 1, Content = Delivery });
        Assert.Equal([Delivery], generator.Inputs);

        var results = await policies.SearchAsync(Question, top: 1).ToListAsync();

        Assert.Equal([Delivery, Question], generator.Inputs);
        Assert.Equal(1d, Assert.Single(results).Score);
    }

    [Theory]
    [InlineData(2, null, new int[] { 3, 2 })]
    [InlineData(3, 0.85, new int[] { 3 })]
    [InlineData(3, 0.5, new int[] { 3, 2 })]
    public async Task RanksByCosineSimilarityAndAppliesLimits(int top, double? threshold, int[] expected)
    {
        await policies.EnsureCollectionExistsAsync();
        await policies.UpsertAsync([
            new PolicyRecord { Id = 1, Content = Returns },
            new PolicyRecord { Id = 2, Content = Tracking },
            new PolicyRecord { Id = 3, Content = Delivery }
        ]);

        var results = await policies.SearchAsync(Question, top,
            options: new() { ScoreThreshold = threshold }).ToListAsync();

        Assert.Equal(expected, results.Select(result => result.Record.Id));
    }

    public void Dispose()
    {
        policies.Dispose();
        store.Dispose();
        generator.Dispose();
    }

    public sealed class PolicyRecord
    {
        [VectorStoreKey]
        public int Id { get; set; }

        [VectorStoreData]
        public required string Content { get; set; }

        [VectorStoreVector(2, DistanceFunction = DistanceFunction.CosineSimilarity)]
        public string Embedding => Content;
    }

    private sealed class SimulatedGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public List<string> Inputs { get; } = [];

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var embeddings = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var text in values)
            {
                Inputs.Add(text);
                float[] vector = text switch
                {
                    Delivery or Question => [1, 0],
                    Tracking => [4, 3],
                    Returns => [0, 1],
                    _ => throw new ArgumentException("Unexpected text.", nameof(values))
                };
                embeddings.Add(new Embedding<float>(vector));
            }

            return Task.FromResult(embeddings);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
