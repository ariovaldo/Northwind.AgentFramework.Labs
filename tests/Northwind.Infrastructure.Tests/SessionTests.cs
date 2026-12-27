using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Northwind.Application.AI.Agents;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Agents.Foundry;
using Northwind.Infrastructure.AI.Agents.Ollama;
using Northwind.Infrastructure.AI.Tools;

public class SessionTests
{
    private sealed class Clock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    private static OrderTools CreateTools() => new(new OrderService(new AgentTests.Repository()));

    [Theory]
    [InlineData("SlidingWindow", false)]
    [InlineData("Summarization", true)]
    public async Task ReducesHistoryBeforeTheNextQuestion(string strategy, bool expectSummary)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessions = new SupportAgentSessions(cache);
        var settings = AgentTests.Conversation(strategy, maxMessages: 2);
        int summaries = 0;
        ChatMessage[] context = [];
        using var client = new ScriptedClient((options, messages) =>
        {
            if (options?.Tools is not { Count: > 0 })
            {
                summaries++;
                Assert.Contains(messages, m => m.Text.Contains("10248"));
                return new(ChatRole.Assistant, "Summary of the first order");
            }

            context = messages;
            return new(ChatRole.Assistant, "Shipped");
        });
        ICustomerSupportAgent CreateAgent()
        {
            var factory = AgentTests.CreateFactory(client, CreateTools(), settings);
            return expectSummary
                ? new FoundryCustomerSupportAgent(factory, sessions)
                : new OllamaCustomerSupportAgent(factory, sessions);
        }

        var id = (await CreateAgent().AskAsync("Status of 10248?"))!.SessionId;
        await CreateAgent().AskAsync("Status of 10250?", id);
        Assert.Equal(0, summaries);
        await CreateAgent().AskAsync("What is its requested date?", id);

        Assert.Equal(expectSummary ? 1 : 0, summaries);
        Assert.Equal(expectSummary, context.Any(m => m.Text.Contains("Summary of the first order")));
        Assert.Equal(["Status of 10250?", "What is its requested date?"],
            context.Where(m => m.Role == ChatRole.User).Select(m => m.Text).ToArray());
    }

    [Fact]
    public async Task HistoryFollowsSessionAcrossAgentsAndStaysWithinProvider()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessions = new SupportAgentSessions(cache);
        using var client = new ScriptedClient((_, messages) =>
        {
            var questions = messages.Where(m => m.Role == ChatRole.User).Select(m => m.Text).ToArray();
            if (questions.Last() == "What is its requested delivery date?")
            {
                Assert.Equal(["Status of 10248?", "What is its requested delivery date?"], questions);
                Assert.Contains(messages, m => m.Role == ChatRole.Assistant && m.Text == "Shipped");
                return new(ChatRole.Assistant, "2026-01-16");
            }

            Assert.Single(questions);
            return new(ChatRole.Assistant, "Shipped");
        });
        OllamaCustomerSupportAgent CreateAgent() => new(AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation()), sessions);
        var first = await CreateAgent().AskAsync("Status of 10248?");
        var other = await CreateAgent().AskAsync("Status of 10250?");
        Assert.NotEqual(first!.SessionId, other!.SessionId);
        var foundry = new FoundryCustomerSupportAgent(
            AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation("Summarization")), sessions);
        Assert.Null(await foundry.AskAsync("Hello", first.SessionId));
        var reply = await CreateAgent().AskAsync("What is its requested delivery date?", first.SessionId);
        Assert.Equal(first.SessionId, reply!.SessionId);
        Assert.Equal("2026-01-16", reply.Answer);
    }

    [Fact]
    public async Task FoundryExpiresAfterThirtyMinutesSinceLastAccess()
    {
        var clock = new Clock();
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = clock });
        using var client = new ScriptedClient((_, _) => new(ChatRole.Assistant, "OK"));
        var agent = new FoundryCustomerSupportAgent(
            AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation("Summarization")), new SupportAgentSessions(cache));
        var id = (await agent.AskAsync("Hello"))!.SessionId;
        clock.UtcNow = clock.UtcNow.AddMinutes(29);
        Assert.NotNull(await agent.AskAsync("Second", id));
        clock.UtcNow = clock.UtcNow.AddMinutes(29);
        Assert.NotNull(await agent.AskAsync("Third", id));
        clock.UtcNow = clock.UtcNow.AddMinutes(30);
        Assert.Null(await agent.AskAsync("Expired", id));
        Assert.Null(await agent.AskAsync("Unknown", Guid.NewGuid()));
    }

    [Fact]
    public async Task OnlyTheBusySessionWaitsAndWaitingCanBeCancelled()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        using var client = new ScriptedClient((_, messages) =>
        {
            if (messages.Last().Text == "Busy")
            {
                entered.SetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            }
            return new(ChatRole.Assistant, "OK");
        });
        var sessions = new SupportAgentSessions(cache);
        OllamaCustomerSupportAgent CreateAgent() => new(AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation()), sessions);
        var id = (await CreateAgent().AskAsync("Hello"))!.SessionId;
        var busy = Task.Run(() => CreateAgent().AskAsync("Busy", id));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancellation = new CancellationTokenSource();
            var waiting = CreateAgent().AskAsync("Waiting", id, cancellation.Token);
            Assert.False(waiting.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            Assert.NotNull(await CreateAgent().AskAsync("Independent"));
        }
        finally
        {
            release.Set();
        }
        await busy;
        Assert.NotNull(await CreateAgent().AskAsync("Next", id));
    }

    [Fact]
    public async Task SharesHistoryAndReleasesSessionAfterInterruptedStream()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        ChatMessage[] history = [];
        using var client = new ScriptedClient((_, messages) =>
        {
            history = messages;
            return new(ChatRole.Assistant, "Shipped");
        });
        var factory = AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation());
        var agent = new OllamaCustomerSupportAgent(factory, new SupportAgentSessions(cache));
        var first = await agent.StreamAsync("Order 10248").ToListAsync();
        var id = first.First().SessionId;
        await agent.AskAsync("Date?", id);
        Assert.Contains(history, m => m.Text == "Order 10248");

        using var source = new CancellationTokenSource();
        await using (var stream = agent.StreamAsync("Again", id, source.Token).GetAsyncEnumerator())
        {
            Assert.True(await stream.MoveNextAsync());
            Assert.Contains(history, m => m.Text == "Date?");
            source.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.MoveNextAsync().AsTask());
        }

        Assert.NotNull(await agent.AskAsync("Retry", id).WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
