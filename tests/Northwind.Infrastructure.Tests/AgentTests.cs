using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Northwind.Infrastructure.AI.Configuration;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Agents.Ollama;
using Northwind.Infrastructure.AI.Middleware;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.Data.Seed;

// Tests tool selection, policy retrieval and validation of structured replies.
public class AgentTests
{
    internal static SupportAgentFactory CreateFactory(IChatClient client, OrderTools tools, ConversationOptions settings,
        Microsoft.Agents.AI.TextSearchProvider? policies = null)
        => new(client, tools, settings,
            new AgentMiddleware(NullLogger<AgentMiddleware>.Instance),
            new FunctionCallingMiddleware(NullLogger<FunctionCallingMiddleware>.Instance),
            new ChatClientMiddleware(NullLogger<ChatClientMiddleware>.Instance), policies);

    internal sealed class TestLogger<T>(List<string>? messages = null) : ILogger<T>
    {
        public List<string> Messages { get; } = messages ?? [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    internal static ConversationOptions Conversation(string strategy = "SlidingWindow", int maxMessages = 10)
        => new() { HistoryStrategy = strategy, MaxMessages = maxMessages };

    internal sealed class Repository : IOrderRepository
    {
        public Task<bool> SaveCancellationAsync(Order order, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public int Reads { get; private set; }
        public Exception? ReadFailure { get; init; }

        public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        {
            Reads++;
            if (ReadFailure is not null)
                throw ReadFailure;
            return Task.FromResult(OrderSeedData.Orders.SingleOrDefault(o => o.Id == orderId));
        }
    }

    [Fact]
    public async Task CancellationSupportUsesSuppliedContextWithoutToolsOrPolicySearch()
    {
        const string context = "Order 10249 is pending. Cancellation requires confirmation.";
        const string answer = "Please confirm before cancelling order 10249.";
        var searches = 0;
        var provider = PolicyContext.Create((_, _, _) =>
        {
            searches++;
            return Task.FromResult<IReadOnlyList<PolicyMatch>>([]);
        }, NullLogger.Instance);
        using var client = new ScriptedClient((options, messages) =>
        {
            Assert.Empty(options?.Tools ?? []);
            Assert.Contains(messages, m => m.Role == ChatRole.User && m.Text == context);
            return new(ChatRole.Assistant, answer);
        });
        var tools = new OrderTools(new OrderService(new Repository()));
        var agent = CreateFactory(client, tools, Conversation(), provider).CreateCancellationSupportAgent();

        var response = await agent.RunAsync(context);

        Assert.Equal(answer, response.Text);
        Assert.Equal(0, searches);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GroundsOrderQuestionWithPolicy(bool stream)
    {
        const string question = "Can I cancel order 10248?";
        const string policy = "Shipped orders cannot be cancelled.";
        var queries = new List<string>();
        var provider = PolicyContext.Create((query, top, token) =>
        {
            queries.Add(query);
            return Task.FromResult<IReadOnlyList<PolicyMatch>>(
                [new("cancellation.md", "Shipped orders", policy, 0.9)]);
        }, NullLogger.Instance);
        var repository = new Repository();
        using var client = new ScriptedClient((options, messages) =>
        {
            var context = string.Join("\n", messages.Select(m => m.Text));
            Assert.Contains("cancellation.md", context);
            Assert.Contains("Shipped orders", context);
            Assert.Contains(policy, context);
            if (messages.Any(m => m.Role == ChatRole.Tool))
                return new(ChatRole.Assistant, "Shipped [cancellation.md]");

            var tool = options!.Tools!.OfType<AIFunction>().Single(t => t.Name.Contains("Status"));
            return new(ChatRole.Assistant, [new FunctionCallContent("status", tool.Name,
                new Dictionary<string, object?> { ["orderId"] = 10248 })]);
        });
        var factory = CreateFactory(client, new OrderTools(new OrderService(repository)), Conversation(), provider);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var agent = new OllamaCustomerSupportAgent(factory, new SupportAgentSessions(cache));
        var answer = stream
            ? string.Concat((await agent.StreamAsync(question).ToListAsync()).Select(p => p.Answer))
            : (await agent.AskAsync(question))!.Answer;
        Assert.Equal("Shipped [cancellation.md]", answer);
        Assert.Equal(question, Assert.Single(queries));
        Assert.Equal(1, repository.Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunsAgentAndReturnsStructuredResultToModel(bool stream)
    {
        var repository = new Repository();
        var tools = new OrderTools(new OrderService(repository));
        string? functionName = null;
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            if (++calls == 1)
            {
                Assert.Equal(4, options!.Tools!.Count);
                var tool = options.Tools.OfType<AIFunction>().Single(t => t.Name.Contains("Details"));
                functionName = tool.Name;
                Assert.DoesNotContain("cancellationToken", tool.JsonSchema.ToString());
                return new(ChatRole.Assistant, [new FunctionCallContent("call1", tool.Name,
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);
            }
            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Null(result.Exception);
            var json = Assert.IsType<JsonElement>(result.Result);
            Assert.Equal(10248, json.GetProperty("orderId").GetInt32());
            Assert.Equal("Shipped", json.GetProperty("status").GetString());
            return new(ChatRole.Assistant, [new TextReasoningContent("private"), new TextContent("Ready")]);
        });
        var events = new List<string>();
        var factory = new SupportAgentFactory(client, tools, Conversation(),
            new AgentMiddleware(new TestLogger<AgentMiddleware>(events)),
            new FunctionCallingMiddleware(new TestLogger<FunctionCallingMiddleware>(events)),
            new ChatClientMiddleware(new TestLogger<ChatClientMiddleware>(events)));
        Assert.Equal("CustomerSupportAgent", factory.CreateCustomerSupportAgent().Name);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var agent = new OllamaCustomerSupportAgent(factory, new SupportAgentSessions(cache));
        const string question = "Details of order 10248";
        if (stream)
        {
            var parts = await agent.StreamAsync(question).ToListAsync();
            Assert.Equal("Ready", string.Concat(parts.Select(p => p.Answer)));
        }
        else
        {
            Assert.Equal("Ready", (await agent.AskAsync(question))!.Answer);
        }
        Assert.Equal(2, calls);
        Assert.Equal(1, repository.Reads);
        var prefix = stream ? "Agent CustomerSupportAgent stream" : "Agent CustomerSupportAgent";
        Assert.Equal([
            $"{prefix} started",
            "Chat client call started",
            "Chat client call ended",
            $"Function {functionName} started",
            $"Function {functionName} ended",
            "Chat client call started",
            "Chat client call ended",
            $"{prefix} ended"
        ], events);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    public async Task CorrelatesOrderStatusesByCallId(bool requestTogether, int expectedModelCalls)
    {
        var repository = new Repository();
        var tools = new OrderTools(new OrderService(repository));
        int modelCalls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            modelCalls++;
            var results = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()
                .ToDictionary(r => r.CallId, r => r.Result?.ToString());

            if (modelCalls == 1)
            {
                var calls = new List<AIContent> { Status("call1", 10248) };
                if (requestTogether)
                    calls.Add(Status("call2", 10249));
                return new(ChatRole.Assistant, calls);
            }

            Assert.Equal("Shipped", results["call1"]);
            if (!requestTogether && modelCalls == 2)
            {
                Assert.Single(results);
                return new(ChatRole.Assistant, [Status("call2", 10249)]);
            }

            Assert.Equal(2, results.Count);
            Assert.Equal("Pending", results["call2"]);
            return new(ChatRole.Assistant, $"10248 {results["call1"]}, 10249 {results["call2"]}");

            FunctionCallContent Status(string callId, int orderId)
            {
                var tool = options!.Tools!.OfType<AIFunction>().Single(t => t.Name == "GetOrderStatus");
                return new(callId, tool.Name, new Dictionary<string, object?> { ["orderId"] = orderId });
            }
        });
        var agent = CreateFactory(client, tools, Conversation()).CreateCustomerSupportAgent();
        var session = await agent.CreateSessionAsync();

        var response = await agent.RunAsync("What is the status of orders 10248 and 10249?", session);

        Assert.Equal("10248 Shipped, 10249 Pending", response.Text);
        Assert.Equal(expectedModelCalls, modelCalls);
        Assert.Equal(2, repository.Reads);
    }

    [Fact]
    public async Task DisablesToolChoiceForOneRunOnly()
    {
        var repository = new Repository();
        var tools = new OrderTools(new OrderService(repository));
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            var mode = options!.ToolMode ?? ChatToolMode.Auto;
            Assert.Equal(++calls == 1 ? ChatToolMode.None : ChatToolMode.Auto, mode);
            return new(ChatRole.Assistant, "Please provide the order ID.");
        });
        var agent = CreateFactory(client, tools, Conversation()).CreateCustomerSupportAgent();
        var session = await agent.CreateSessionAsync();
        var options = new ChatClientAgentRunOptions(new ChatOptions { ToolMode = ChatToolMode.None });

        await agent.RunAsync("Where is my order?", session, options);
        await agent.RunAsync("What information do you need?", session);

        Assert.Equal(2, calls);
        Assert.Equal(0, repository.Reads);
    }

    [Fact]
    public async Task RequiresAToolInitiallyAndAllowsSequentialLookups()
    {
        var repository = new Repository();
        var tools = new OrderTools(new OrderService(repository));
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            calls++;
            Assert.False(options!.AllowMultipleToolCalls);
            Assert.Equal(calls == 1 ? ChatToolMode.RequireAny : ChatToolMode.Auto,
                options.ToolMode ?? ChatToolMode.Auto);
            var results = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToArray();
            Assert.Equal(calls - 1, results.Length);
            if (calls == 3)
                return new(ChatRole.Assistant, "10248 Shipped, 10249 Pending");

            var status = options.Tools!.OfType<AIFunction>().Single(t => t.Name == "GetOrderStatus");
            return new(ChatRole.Assistant, [new FunctionCallContent($"call{calls}", status.Name,
                new Dictionary<string, object?> { ["orderId"] = calls == 1 ? 10248 : 10249 })]);
        });
        var agent = CreateFactory(client, tools, Conversation()).CreateCustomerSupportAgent();
        var session = await agent.CreateSessionAsync();
        var options = new ChatClientAgentRunOptions(new ChatOptions
        {
            ToolMode = ChatToolMode.RequireAny,
            AllowMultipleToolCalls = false
        });

        await agent.RunAsync("What is the status of orders 10248 and 10249?", session, options);

        Assert.Equal(3, calls);
        Assert.Equal(2, repository.Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DistinguishesMissingOrderFromToolFailure(bool fail)
    {
        var repository = new Repository
        {
            ReadFailure = fail ? new InvalidOperationException("private diagnostic") : null
        };
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            if (++calls == 1)
                return StatusRequest("call1", 999999);

            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal("call1", result.CallId);
            if (fail)
            {
                Assert.IsType<InvalidOperationException>(result.Exception);
                Assert.False(string.IsNullOrWhiteSpace(result.Result?.ToString()));
                Assert.DoesNotContain("private diagnostic", result.Result?.ToString());
                return new(ChatRole.Assistant, "Status unavailable.");
            }

            Assert.Null(result.Exception);
            Assert.Equal("Order not found", result.Result?.ToString());
            return new(ChatRole.Assistant, "Order not found.");
        });
        var agent = CreateFactory(client, new OrderTools(new OrderService(repository)), Conversation())
            .CreateCustomerSupportAgent();

        await agent.RunAsync("Status of order 999999?", await agent.CreateSessionAsync());

        Assert.Equal(2, calls);
        Assert.Equal(1, repository.Reads);
    }

    [Fact]
    public async Task LimitsRepeatedStatusRequests()
    {
        var repository = new Repository();
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            calls++;
            if (options!.Tools is { Count: > 0 })
                return StatusRequest($"call{calls}", 10248);

            return new(ChatRole.Assistant, "10248 Shipped");
        });
        var agent = CreateFactory(client, new OrderTools(new OrderService(repository)), Conversation())
            .CreateCustomerSupportAgent();
        var loop = agent.GetService<FunctionInvokingChatClient>();
        Assert.NotNull(loop);
        loop.MaximumIterationsPerRequest = 2;

        var response = await agent.RunAsync("Status of order 10248?", await agent.CreateSessionAsync());

        Assert.Equal("10248 Shipped", response.Text);
        Assert.Equal(3, calls);
        Assert.Equal(2, repository.Reads);
    }

    [Fact]
    public async Task StopsImmediatelyWhenNoToolErrorsAreAllowed()
    {
        var repository = new Repository { ReadFailure = new InvalidOperationException("private diagnostic") };
        using var client = new ScriptedClient((options, messages) => StatusRequest("call1", 10248));
        var agent = CreateFactory(client, new OrderTools(new OrderService(repository)), Conversation())
            .CreateCustomerSupportAgent();
        var loop = agent.GetService<FunctionInvokingChatClient>();
        Assert.NotNull(loop);
        loop.MaximumConsecutiveErrorsPerRequest = 0;
        var session = await agent.CreateSessionAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => agent.RunAsync("Status of order 10248?", session));

        Assert.Same(repository.ReadFailure, error);
        Assert.Equal(1, repository.Reads);
    }

    private static ChatMessage StatusRequest(string callId, int orderId)
        => new(ChatRole.Assistant, [new FunctionCallContent(callId, "GetOrderStatus",
            new Dictionary<string, object?> { ["orderId"] = orderId })]);

    [Fact]
    public async Task KeepsOrderToolsAvailableWhenPolicySearchFails()
    {
        var logger = new TestLogger<PolicyIngestion>();
        var provider = PolicyContext.Create((_, _, _) => throw new HttpRequestException("private"), logger);
        using var client = new ScriptedClient((options, messages) =>
        {
            Assert.Equal(4, options!.Tools!.Count);
            Assert.DoesNotContain(messages, m => m.Text.Contains("private"));
            return new(ChatRole.Assistant, "Ready");
        });
        var factory = CreateFactory(client, new OrderTools(new OrderService(new Repository())), Conversation(), provider);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var agent = new OllamaCustomerSupportAgent(factory, new SupportAgentSessions(cache));
        Assert.Equal("Ready", (await agent.AskAsync("Order 10248?"))!.Answer);
        Assert.DoesNotContain("private", Assert.Single(logger.Messages));
    }

    [Fact]
    public async Task ToolsDelegateAndHandleMissingOrders()
    {
        var repository = new Repository();
        var tools = new OrderTools(new OrderService(repository));
        Assert.Equal("Pending", await tools.GetOrderStatusAsync(10249));
        Assert.Equal("2026-01-17", await tools.GetRequestedDeliveryDateAsync(10249));
        Assert.Equal("Order not found", await tools.GetOrderStatusAsync(0));
        Assert.Equal("Order not found", await tools.GetRequestedDeliveryDateAsync(0));
        Assert.Null(await tools.GetOrderDetailsAsync(0));
        Assert.Equal(5, repository.Reads);
    }

    [LiveFact]
    [Trait("Category", "Ollama")]
    public async Task LiveModelRequestsAnOrder()
    {
        var repository = new Repository();
        var tools = new OrderTools(new OrderService(repository));
        var endpoint = Environment.GetEnvironmentVariable("AI__Ollama__Endpoint")
            ?? throw new InvalidOperationException("Set AI__Ollama__Endpoint for the live test.");
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(endpoint),
            Timeout = TimeSpan.FromSeconds(int.Parse(Environment.GetEnvironmentVariable("AI__Ollama__TimeoutSeconds") ?? "300"))
        };
        using var client = new OllamaSharp.OllamaApiClient(http,
            Environment.GetEnvironmentVariable("AI__Ollama__ModelName") ?? "qwen3.5:2b");
        using var timeout = new CancellationTokenSource(http.Timeout * 3);
        var agent = CreateFactory(client, tools, Conversation()).CreateCustomerSupportAgent();
        var response = await agent.RunAsync("What is the status of order 10248?", cancellationToken: timeout.Token);
        Assert.True(repository.Reads > 0);
        Assert.Contains("shipped", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StructuredTurnUsesSchemaToolsAndSharedHistory(bool stream)
    {
        var repository = new Repository();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = new ScriptedClient((options, messages) =>
        {
            if (messages.Last().Text == "Next")
            {
                Assert.Contains(messages, m => m.Text.Contains("Shipped"));
                Assert.False(options?.ResponseFormat is ChatResponseFormatJson);
                return new(ChatRole.Assistant, "OK");
            }

            Assert.IsType<ChatResponseFormatJson>(options!.ResponseFormat);
            Assert.Contains("requestedDeliveryDate", options.Instructions);
            if (!messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Any())
            {
                var tool = options.Tools!.Single(t => t.Name.Contains("Details"));
                return new(ChatRole.Assistant, [new FunctionCallContent("call1", tool.Name,
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);
            }

            return new(ChatRole.Assistant, """
                {"message":"Shipped","orders":[{"orderId":10248,"status":"Shipped","requestedDeliveryDate":"2026-01-16"}],"followUpSuggestions":[]}
                """);
        });
        var functions = new TestLogger<FunctionCallingMiddleware>();
        var factory = new SupportAgentFactory(client, new OrderTools(new OrderService(repository)), Conversation(),
            new AgentMiddleware(NullLogger<AgentMiddleware>.Instance), new FunctionCallingMiddleware(functions),
            new ChatClientMiddleware(NullLogger<ChatClientMiddleware>.Instance));
        var agent = new OllamaCustomerSupportAgent(factory, new SupportAgentSessions(cache));
        var last = stream ? (await agent.StreamStructuredAsync("Order 10248").ToListAsync()).Last() : null;
        var reply = stream ? null : await agent.AskStructuredAsync("Order 10248");
        var answer = last?.Result ?? reply!.Answer!;
        Assert.Equal(new DateOnly(2026, 1, 16), Assert.Single(answer.Orders).RequestedDeliveryDate);
        Assert.Equal(1, repository.Reads);
        Assert.Equal(2, functions.Messages.Count);
        functions.Messages.Clear();
        Assert.Equal("OK", (await agent.AskAsync("Next", last?.SessionId ?? reply!.SessionId))!.Answer);
        Assert.Empty(functions.Messages);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("{}")]
    [InlineData("""{"message":"Shipped","orders":[{"orderId":10248,"status":"Shipped"}],"followUpSuggestions":[]}""")]
    [InlineData("""{"message":"Delivered","orders":[{"orderId":10248,"status":"Delivered","requestedDeliveryDate":"2026-01-16"}],"followUpSuggestions":[]}""")]
    [InlineData("""{"message":"Shipped","orders":[{"orderId":10248,"status":"Shipped","requestedDeliveryDate":"2026-02-30"}],"followUpSuggestions":[]}""")]
    [InlineData("""{"message":"Hi","orders":[null],"followUpSuggestions":[]}""")]
    public async Task RejectsInvalidStructuredResponses(string json)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        using var client = new ScriptedClient((_, _) => new(ChatRole.Assistant, json));
        var factory = CreateFactory(client, new OrderTools(new OrderService(new Repository())), Conversation());
        var agent = new OllamaCustomerSupportAgent(factory, new SupportAgentSessions(cache));
        await Assert.ThrowsAnyAsync<JsonException>(() => agent.AskStructuredAsync("Hello"));
        await Assert.ThrowsAnyAsync<JsonException>(() => agent.StreamStructuredAsync("Hello").ToListAsync().AsTask());
    }
}

// Enables live service tests according to the environment configuration.
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NORTHWIND_LIVE") != "1")
            Skip = "Set NORTHWIND_LIVE=1 to run against Ollama.";
    }
}
