using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Application.AI.Agents;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Agents.Foundry;
using Northwind.Infrastructure.AI.Agents.Ollama;
using Northwind.Infrastructure.AI.Tools;

// Tests history, expiration and concurrent turns within a session.
public class SessionTests
{
    private sealed class Clock : TimeProvider, ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ResumesApprovalAcrossRequests(bool stream, bool structured)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessions = new SupportAgentSessions(cache);
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            if (++calls == 1)
                return new(ChatRole.Assistant, [new FunctionCallContent("call1", "CancelOrder",
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);

            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal("Order cannot be cancelled", result.Result?.ToString());
            Assert.Equal(structured, options?.ResponseFormat is ChatResponseFormatJson);
            return new(ChatRole.Assistant, structured
                ? """{"message":"Shipped","orders":[],"followUpSuggestions":[]}"""
                : "Shipped");
        });
        var searches = new List<string>();
        OllamaCustomerSupportAgent CreateAgent() =>
            new(AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation(),
                PolicyContext.Create((query, _, _) =>
                {
                    searches.Add(query);
                    return Task.FromResult<IReadOnlyList<PolicyMatch>>([]);
                }, NullLogger.Instance)), sessions);

        var agent = CreateAgent();
        const string message = "Cancel 10248";
        Guid id;
        ToolApproval approval;
        if (stream)
        {
            var parts = structured ? agent.StreamStructuredAsync(message) : agent.StreamAsync(message);
            var last = (await parts.ToListAsync()).Last();
            id = last.SessionId;
            approval = Assert.Single(last.Approvals!);
        }
        else if (structured)
        {
            var reply = await agent.AskStructuredAsync(message);
            id = reply!.SessionId;
            approval = Assert.Single(reply.Approvals!);
        }
        else
        {
            var reply = await agent.AskAsync(message);
            id = reply!.SessionId;
            approval = Assert.Single(reply.Approvals!);
        }
        Assert.Equal("CancelOrder", approval.FunctionName);
        Assert.Equal(10248, approval.Arguments["orderId"]);
        Assert.Equal(ApprovalError.Pending, (await Assert.ThrowsAsync<ApprovalException>(
            () => agent.AskAsync("yes", id))).Error);
        var decisions = new[] { new ApprovalDecision(approval.ApprovalId, true) };
        var resumed = await CreateAgent().DecideAsync(id, decisions, default);
        Assert.Equal(id, resumed!.SessionId);
        Assert.Equal("Shipped", structured ? resumed.Result!.Message : resumed.Answer);
        Assert.Equal(message, Assert.Single(searches));
        Assert.Equal(ApprovalError.Duplicate, (await Assert.ThrowsAsync<ApprovalException>(
            () => agent.DecideAsync(id, decisions, default))).Error);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ConcurrentDecisionsResumeOnlyOnce()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessions = new SupportAgentSessions(cache);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using var client = new ScriptedClient((_, _) =>
        {
            if (++calls == 1)
                return new(ChatRole.Assistant, [new FunctionCallContent("call1", "CancelOrder",
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);
            entered.SetResult();
            release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            return new(ChatRole.Assistant, "Rejected");
        });
        var agent = new OllamaCustomerSupportAgent(
            AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation()), sessions);
        var reply = await agent.AskAsync("Cancel 10248");
        var decision = new ApprovalDecision(Assert.Single(reply!.Approvals!).ApprovalId, false);
        var first = Task.Run(() => agent.DecideAsync(reply.SessionId, [decision], default));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = agent.DecideAsync(reply.SessionId, [decision], default);
        release.SetResult();
        Assert.Equal("Rejected", (await first)!.Answer);
        Assert.Equal(ApprovalError.Duplicate, (await Assert.ThrowsAsync<ApprovalException>(() => second)).Error);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ValidatesEntireBatchBeforeResuming(bool expire)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var clock = new Clock();
        var sessions = new SupportAgentSessions(cache, clock: clock);
        int calls = 0;
        using var client = new ScriptedClient((_, messages) =>
        {
            if (++calls == 1)
                return new(ChatRole.Assistant, [
                    new FunctionCallContent("a", "CancelOrder", new Dictionary<string, object?> { ["orderId"] = 10249 }),
                    new FunctionCallContent("b", "CancelOrder", new Dictionary<string, object?> { ["orderId"] = 10251 })]);
            Assert.Equal(2, messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Count());
            return new(ChatRole.Assistant, "Rejected");
        });
        var factory = AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation());
        var agent = new OllamaCustomerSupportAgent(factory, sessions);
        var reply = await agent.AskAsync("Cancel both");
        var id = reply!.SessionId;
        var decisions = reply.Approvals!.Select(a => new ApprovalDecision(a.ApprovalId, false, "No")).ToArray();
        Assert.Equal(2, decisions.Length);
        Assert.Null(await new FoundryCustomerSupportAgent(factory, sessions).DecideAsync(id, decisions, default));
        async Task<ApprovalError> Error(params ApprovalDecision[] batch)
            => (await Assert.ThrowsAsync<ApprovalException>(() => agent.DecideAsync(id, batch, default))).Error;
        Assert.Equal(ApprovalError.Unknown, await Error(new ApprovalDecision(Guid.NewGuid(), true)));
        Assert.Equal(ApprovalError.Incomplete, await Error(decisions[0]));
        Assert.Equal(ApprovalError.Duplicate, await Error(decisions[0], decisions[0]));
        Assert.Equal(1, calls);
        if (expire)
        {
            clock.UtcNow = clock.UtcNow.AddMinutes(5);
            Assert.Equal(ApprovalError.Expired, await Error(decisions));
            Assert.Equal(1, calls);
        }
        else
        {
            Assert.Equal("Rejected", (await agent.DecideAsync(id, decisions, default))!.Answer);
        }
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

    [Theory]
    [InlineData(0, false, false, false)]
    [InlineData(1, false, true, false)]
    [InlineData(2, false, true, false)]
    [InlineData(1, true, false, true)]
    [InlineData(2, true, true, true)]
    public async Task PolicySearchMemoryIsSeparateFromChatHistory(
        int limit, bool includeAssistant, bool expectQuestion, bool expectAnswer)
    {
        const string first = "What is your cancellation policy?";
        const string answer = "Pending orders can be cancelled.";
        const string followUp = "And what if it has already shipped?";
        var queries = new List<string>();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var sessions = new SupportAgentSessions(cache);
        using var client = new ScriptedClient((_, messages) =>
        {
            if (queries.Count == 3)
            {
                Assert.Contains(messages, m => m.Role == ChatRole.User && m.Text == first);
                Assert.Contains(messages, m => m.Role == ChatRole.Assistant && m.Text == answer);
            }
            return new(ChatRole.Assistant, answer);
        });

        OllamaCustomerSupportAgent CreateAgent()
        {
            var provider = new TextSearchProvider((query, _) =>
            {
                queries.Add(query);
                return Task.FromResult<IEnumerable<TextSearchProvider.TextSearchResult>>([]);
            }, new TextSearchProviderOptions
            {
                RecentMessageMemoryLimit = limit,
                RecentMessageRolesIncluded = includeAssistant ? [ChatRole.User, ChatRole.Assistant] : null
            });
            return new(AgentTests.CreateFactory(client, CreateTools(), AgentTests.Conversation(), provider), sessions);
        }

        var opening = await CreateAgent().AskAsync(first);
        await CreateAgent().AskAsync(followUp);
        await CreateAgent().AskAsync(followUp, opening!.SessionId);

        Assert.Equal(3, queries.Count);
        Assert.Equal(first, queries[0]);
        Assert.Equal(followUp, queries[1]);
        Assert.EndsWith(followUp, queries[2]);
        Assert.Equal(expectQuestion, queries[2].Contains(first));
        Assert.Equal(expectAnswer, queries[2].Contains(answer));
        if (limit == 0)
            Assert.Equal(followUp, queries[2]);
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
