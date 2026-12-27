using System.Numerics.Tensors;
using Microsoft.Extensions.AI;

// Checks vector dimensions and cosine similarity comparisons.
public class EmbeddingTests
{
    private const string Question = "Where is my order?";
    private const string Tracking = "Can I track my shipment?";
    private const string Returns = "How do I return a defective product?";

    [Fact]
    public async Task GeneratesEmbeddingWithExpectedDimensions()
    {
        using IEmbeddingGenerator<string, Embedding<float>> generator = new SimulatedGenerator();

        var vector = await generator.GenerateVectorAsync(Question);

        Assert.Equal(2, vector.Length);
        Assert.Equal(new float[] { 1, 0 }, vector.ToArray());
    }

    [Fact]
    public async Task GeneratesEmbeddingsForMultipleInputs()
    {
        using var generator = new SimulatedGenerator();

        var embeddings = await generator.GenerateAsync([Tracking, Returns]);

        Assert.Collection(embeddings,
            item => Assert.Equal(new float[] { 0.9f, 0.1f }, item.Vector.ToArray()),
            item => Assert.Equal(new float[] { 0, 1 }, item.Vector.ToArray()));
    }

    [Theory]
    [InlineData(Question, 1f)]
    [InlineData(Tracking, 0.993884f)]
    [InlineData(Returns, 0f)]
    public async Task ComparesSimulatedVectorsByCosineSimilarity(string text, float expected)
    {
        using IEmbeddingGenerator<string, Embedding<float>> generator = new SimulatedGenerator();

        var question = await generator.GenerateVectorAsync(Question);
        var candidate = await generator.GenerateVectorAsync(text);

        float similarity = TensorPrimitives.CosineSimilarity(question.Span, candidate.Span);

        Assert.Equal(expected, similarity, precision: 5);
    }

    private sealed class SimulatedGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var embeddings = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var text in values)
            {
                float[] vector = text switch
                {
                    Question => [1, 0],
                    Tracking => [0.9f, 0.1f],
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
