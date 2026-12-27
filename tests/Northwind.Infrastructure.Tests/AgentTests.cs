using System.Text.Json;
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

        public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(OrderSeedData.Orders.SingleOrDefault(o => o.Id == orderId));
        }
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

public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NORTHWIND_LIVE") != "1")
            Skip = "Set NORTHWIND_LIVE=1 to run against Ollama.";
    }
}
