using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.AI.MultiAgent.GroupChat;
using Northwind.Infrastructure.AI.MultiAgent.Handoff;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.AI.Workflows;
using Northwind.Infrastructure.Observability;
using Xunit.Abstractions;

// Lesson 09.5 - Each run uses the same question and order with fresh history.
public class MultiAgentEvaluationTests(ITestOutputHelper output)
{
    private const int OrderId = 10249;
    private const string Question = "What is the requested delivery date for order 10249? Use yyyy-MM-dd. Is it guaranteed?";

    [Theory]
    [InlineData("Sequential", 0)]
    [InlineData("Single", 2)]
    [InlineData("Handoff", 3)]
    [InlineData("GroupChat", 2)]
    public async Task DeliveryPreservesRequestedDateWithoutGuarantee(string strategy, int expectedCalls)
    {
        var repository = new AgentTests.Repository();
        var calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            calls++;
            var tools = options!.Tools!;
            if (strategy == "Handoff" && calls == 1)
            {
                var target = Assert.Single(tools, t => t.Description.Contains("Requested delivery"));
                return new(ChatRole.Assistant, [new FunctionCallContent("route", target.Name, new Dictionary<string, object?>())]);
            }
            if (strategy == "GroupChat")
            {
                Assert.Contains(messages, m => m.Text.Contains(Question) && m.Text.Contains("2026-01-17"));
                if (calls == 2)
                    return new(ChatRole.Assistant, "APPROVED");
            }
            else if (messages.Last().Role != ChatRole.Tool)
            {
                var tool = Assert.Single(tools, t => t.Name == "GetRequestedDeliveryDate");
                return new(ChatRole.Assistant, [new FunctionCallContent("date", tool.Name,
                    new Dictionary<string, object?> { ["orderId"] = OrderId })]);
            }
            else
            {
                var result = Assert.Single(messages.Last().Contents.OfType<FunctionResultContent>());
                Assert.Contains("2026-01-17", result.Result!.ToString());
            }
            return new(ChatRole.Assistant, "Requested delivery date: 2026-01-17 (not guaranteed).");
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var answer = await DeliveryAsync(strategy, client, repository, timeout.Token);
        Assert.Contains("2026-01-17", answer);
        Assert.Contains("not guaranteed", answer);
        Assert.Equal(1, repository.Reads);
        Assert.Equal(expectedCalls, calls);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 3)]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 2)]
    public async Task CancellationPreservesDecisionWhenPolicySearchFails(bool specialists, bool offline, int expectedCalls)
    {
        var repository = new AgentTests.Repository();
        var orders = new OrderService(repository);
        var calls = 0;
        Task<IReadOnlyList<PolicyMatch>> Search(string query, int limit, CancellationToken token)
            => offline ? throw new HttpRequestException("Offline")
                : Task.FromResult<IReadOnlyList<PolicyMatch>>([new("cancellation.md", "Pending", "Confirm first.", 1)]);

        using var client = new ScriptedClient((_, messages) =>
        {
            Interlocked.Increment(ref calls);
            var prompt = Assert.Single(messages, m => m.Role == ChatRole.User).Text;
            if (prompt.StartsWith("Order 10249."))
                return new(ChatRole.Assistant, "Pending");
            if (prompt.StartsWith("[cancellation.md]"))
                return new(ChatRole.Assistant, "Confirm first.");
            Assert.Contains("Pending. Cancellation requires confirmation.", prompt);
            Assert.Contains(offline ? "Policy search unavailable." : "Confirm first.", prompt);
            return new(ChatRole.Assistant, offline ? "Confirmation required. Policy unavailable." : "Confirmation required.");
        });
        var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
        var workflow = specialists
            ? MultiAgentCancellationWorkflow.Build(orders, Search, factory)
            : CancellationSupportWorkflow.Build(orders, Search, factory.CreateCancellationSupportAgent());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var answer = await CancellationSupportWorkflow.RunAsync(workflow, OrderId, timeout.Token);
        Assert.Contains("Confirmation required", answer);
        Assert.Equal(offline, answer.Contains("Policy unavailable"));
        Assert.Equal(expectedCalls, calls);
        Assert.Equal(1, repository.Reads);
    }

    [LiveFact]
    [Trait("Category", "Ollama")]
    public async Task CompareDeliveryWithOllama()
    {
        var endpoint = Environment.GetEnvironmentVariable("AI__Ollama__Endpoint")
            ?? throw new InvalidOperationException("Set AI__Ollama__Endpoint for the live test.");
        var model = Environment.GetEnvironmentVariable("AI__Ollama__ModelName") ?? "qwen3.5:2b";
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(endpoint),
            Timeout = TimeSpan.FromMinutes(5)
        };
        using var client = new OllamaSharp.OllamaApiClient(http, model);
        foreach (var strategy in new[] { "Single", "GroupChat", "GroupChat", "Single" })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            using var root = new Activity("delivery").Start();
            var chats = new ConcurrentQueue<Activity>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == DependencyInjection.ChatSource,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = span =>
                {
                    if (span.TraceId == root.TraceId && span.GetTagItem("gen_ai.operation.name") is "chat")
                        chats.Enqueue(span);
                }
            };
            ActivitySource.AddActivityListener(listener);
            var repository = new AgentTests.Repository();
            var timer = Stopwatch.StartNew();
            var answer = await DeliveryAsync(strategy, client, repository, timeout.Token);
            timer.Stop();
            string Tokens(string tag) => chats.All(c => c.GetTagItem(tag) is not null)
                ? chats.Sum(c => Convert.ToInt64(c.GetTagItem(tag))).ToString() : "n/a";
            Assert.NotEmpty(chats);
            output.WriteLine($"{model} {strategy}: {timer.Elapsed.TotalSeconds:F2}s, {chats.Count} calls, " +
                $"{repository.Reads} reads, tokens in={Tokens("gen_ai.usage.input_tokens")} out={Tokens("gen_ai.usage.output_tokens")}");
            output.WriteLine($"ISO date: {answer?.Contains("2026-01-17") == true}. {answer ?? "Review required"}");
        }
    }

    private static async Task<string?> DeliveryAsync(string strategy, IChatClient client,
        AgentTests.Repository repository, CancellationToken token)
    {
        var orders = new OrderService(repository);
        var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
        switch (strategy)
        {
            case "Single":
                var agent = factory.CreateCustomerSupportAgent(includePolicies: false);
                return (await agent.RunAsync(Question, cancellationToken: token)).Text;
            case "Sequential":
                await using (var run = await InProcessExecution.RunAsync(DeliverySupportWorkflow.Build(orders), OrderId,
                    cancellationToken: token))
                    return Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>()).Data as string;
            case "Handoff":
                await using (var run = await InProcessExecution.OpenStreamingAsync(SupportHandoff.Build(factory), cancellationToken: token))
                    return await SupportHandoff.AskAsync(run, Question, token);
            case "GroupChat":
                return (await new DeliveryGroupChat(orders, factory).AskAsync(OrderId, Question, token))?.Answer;
            default:
                throw new ArgumentOutOfRangeException(nameof(strategy));
        }
    }
}
