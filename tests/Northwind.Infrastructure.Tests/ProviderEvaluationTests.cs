using System.Diagnostics;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Application.Orders;
using Northwind.Infrastructure;
using Northwind.Infrastructure.AI.Tools;
using Xunit.Abstractions;

// Lesson 10.4 - Repeat the question from lesson 09.5 without RAG and start a fresh session for each run.
public class ProviderEvaluationTests(ITestOutputHelper output)
{
    private const string Question = "What is the requested delivery date for order 10249? Use yyyy-MM-dd. Is it guaranteed?";

    private static IChatClient DateOnlyClient(IChatClient client) => client.AsBuilder()
        .ConfigureOptions(options => options.Tools =
            [options.Tools!.Single(tool => tool.Name == "GetRequestedDeliveryDate")])
        .Build();

    private static AIAgent CreateAgent(IChatClient client, AgentTests.Repository repository) =>
        AgentTests.CreateFactory(client, new OrderTools(new OrderService(repository)), AgentTests.Conversation())
            .CreateCustomerSupportAgent(includePolicies: false);

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    public async Task ExposesExpectedToolsToModel(bool dateOnly, int count)
    {
        using var client = new ScriptedClient((options, _) =>
        {
            Assert.Equal(count, options!.Tools!.Count);
            Assert.Contains(options.Tools, tool => tool.Name == "GetRequestedDeliveryDate");
            return new(ChatRole.Assistant, "OK");
        });
        var agent = CreateAgent(dateOnly ? DateOnlyClient(client) : client, new AgentTests.Repository());
        Assert.Equal("OK", (await agent.RunAsync(Question)).Text);
    }

    [LiveProvider]
    public async Task CompareDeliveryTools()
    {
        var provider = Environment.GetEnvironmentVariable("NORTHWIND_EVAL_PROVIDER");
        var config = new ConfigurationManager();
        foreach (var key in new[] { "Ollama:Endpoint", "Ollama:ModelName", "Foundry:Endpoint", "Foundry:Deployment" })
            config[$"AI:{key}"] = Environment.GetEnvironmentVariable($"AI__{key.Replace(":", "__")}");
        config["AI:Ollama:TimeoutSeconds"] = "300";
        await using var services = new ServiceCollection().AddInfrastructure(config).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var client = provider == "Foundry"
            ? scope.ServiceProvider.GetRequiredKeyedService<IChatClient>("Foundry")
            : scope.ServiceProvider.GetRequiredService<IChatClient>();
        var restricted = DateOnlyClient(client);
        for (var round = 0; round <= 3; round++)
        {
            foreach (var dateOnly in new[] { round % 2 == 1, round % 2 == 0 })
            {
                var repository = new AgentTests.Repository();
                var agent = CreateAgent(dateOnly ? restricted : client, repository);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                var timer = Stopwatch.StartNew();
                var reply = await agent.RunAsync(Question, cancellationToken: timeout.Token);
                timer.Stop();
                output.WriteLine($"{provider} round={round} tools={(dateOnly ? 1 : 4)} " +
                    $"seconds={timer.Elapsed.TotalSeconds:F2} reads={repository.Reads} " +
                    $"in={reply.Usage?.InputTokenCount?.ToString() ?? "n/a"} out={reply.Usage?.OutputTokenCount?.ToString() ?? "n/a"}");
                output.WriteLine(reply.Text);
            }
        }
    }

    private sealed class LiveProviderAttribute : FactAttribute
    {
        public LiveProviderAttribute()
        {
            if (Environment.GetEnvironmentVariable("NORTHWIND_EVAL_PROVIDER") is not ("Foundry" or "Ollama"))
                Skip = "Set NORTHWIND_EVAL_PROVIDER to Ollama or Foundry to run the live comparison.";
        }
    }
}
