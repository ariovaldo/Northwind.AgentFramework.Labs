using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Api.Contracts.Support;
using Northwind.Api.Controllers;
using Northwind.Application.AI.Agents;
using Northwind.Application.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;

// Tests HTTP contracts for support, sessions, approvals and direct order queries.
public class ApiTests : WebApplicationFactory<Program>
{
    private sealed class FakeAgent : ICustomerSupportAgent
    {
        public Task<SupportReply?> DecideAsync(Guid sessionId, ApprovalDecision[] decisions, CancellationToken cancellationToken)
        {
            Token = cancellationToken;
            var decision = decisions.Single();
            if (Enum.TryParse<ApprovalError>(decision.Reason, out var error))
                throw new ApprovalException(error);
            return Task.FromResult<SupportReply?>(new(sessionId, decision.Approved ? "Approved" : "Rejected"));
        }

        public CancellationToken? Token { get; private set; }

        public async Task<StructuredSupportReply?> AskStructuredAsync(string message, Guid? sessionId, CancellationToken cancellationToken)
        {
            var reply = await AskAsync(message, sessionId, cancellationToken);
            return reply is null ? null : new(reply.SessionId, new(reply.Answer, [], []));
        }

        public async IAsyncEnumerable<SupportReply> StreamStructuredAsync(string message, Guid? sessionId,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var reply = await AskStructuredAsync(message, sessionId, cancellationToken);
            if (reply is not null)
            {
                yield return new(reply.SessionId, System.Text.Json.JsonSerializer.Serialize(reply.Answer));
                yield return new(reply.SessionId, "", reply.Answer);
            }
        }

        public async IAsyncEnumerable<SupportReply> StreamAsync(string message, Guid? sessionId,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var reply = await AskAsync(message, sessionId, cancellationToken);
            if (reply is null)
            {
                yield break;
            }

            yield return reply;
            if (message == "fail")
            {
                throw new HttpRequestException("private");
            }
        }

        public Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            if (message == "cancel")
                return Task.FromResult<SupportReply?>(new(Guid.NewGuid(), "", Approvals:
                    [new(Guid.NewGuid(), "CancelOrder", new Dictionary<string, object?> { ["orderId"] = 10249 })]));
            return Task.FromResult<SupportReply?>(sessionId == Guid.Empty
                ? null
                : new SupportReply(sessionId ?? Guid.NewGuid(), "Received " + message));
        }
    }

    private readonly FakeAgent agent = new();
    private readonly FakeAgent foundry = new();

    private const string HandoffUrl = "/api/support/ollama/multi-agent/handoff";

    [Fact]
    public async Task HandoffKeepsTheSpecialistAndIsolatesSessions()
    {
        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services => services.AddScoped<IChatClient>(_ => new ScriptedClient((options, messages) =>
            {
                var tools = options!.Tools!;
                if (tools.Count == 3)
                {
                    var target = Assert.Single(tools, t => t.Description.Contains("Order status"));
                    return new(ChatRole.Assistant, [new FunctionCallContent("route", target.Name, new Dictionary<string, object?>())]);
                }
                Assert.Contains(tools, t => t.Name == "GetOrderStatus");
                var inputs = messages.Where(m => m.Role == ChatRole.User).ToArray();
                if (inputs.Length == 1)
                    return new(ChatRole.Assistant, "Which order?");
                if (inputs.Last().Text == "fail")
                    throw new HttpRequestException("private");
                return new(ChatRole.Assistant, inputs.First().Text);
            }))));
        using var client = host.CreateClient();
        var first = await AskHandoffAsync(client, "Check shipment");
        var other = await AskHandoffAsync(client, "Check status");
        Assert.NotEqual(first.SessionId, other.SessionId);
        Assert.Equal("Check shipment", (await AskHandoffAsync(client, "1", first.SessionId)).Answer);
        Assert.Equal("Check status", (await AskHandoffAsync(client, "2", other.SessionId)).Answer);
        var failed = await client.PostAsJsonAsync(HandoffUrl, new { first.SessionId, message = "fail" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        var expired = await client.PostAsJsonAsync(HandoffUrl, new { first.SessionId, message = "retry" });
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
    }

    private sealed class LiveOllamaAttribute : FactAttribute
    {
        public LiveOllamaAttribute()
        {
            if (Environment.GetEnvironmentVariable("NORTHWIND_LIVE") != "1")
                Skip = "Set NORTHWIND_LIVE=1 to run against Ollama.";
        }
    }

    private const string MagenticUrl = "/api/support/ollama/multi-agent/magentic";

    [Theory]
    [InlineData(0, "status", HttpStatusCode.BadRequest)]
    [InlineData(1, " ", HttpStatusCode.BadRequest)]
    [InlineData(99, "status", HttpStatusCode.NotFound)]
    [InlineData(1, "fail", HttpStatusCode.ServiceUnavailable)]
    [InlineData(1, "timeout", HttpStatusCode.GatewayTimeout)]
    [InlineData(1, "stall", HttpStatusCode.OK)]
    [InlineData(1, "Can I cancel my late order?", HttpStatusCode.OK)]
    public async Task MagenticHandlesMissingPoliciesAndStalls(int orderId, string question, HttpStatusCode expected)
    {
        var searches = 0;
        var updates = 0;
        const string answer = "Pending. No carrier tracking or cancellation policy available.";
        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services =>
            {
                services.AddScoped(_ => new Microsoft.Agents.AI.TextSearchProvider((_, _) =>
                {
                    Interlocked.Increment(ref searches);
                    return Task.FromResult<IEnumerable<Microsoft.Agents.AI.TextSearchProvider.TextSearchResult>>([]);
                }));
                services.AddScoped<IChatClient>(_ => new ScriptedClient((options, messages) =>
                {
                    if (question == "fail")
                        throw new HttpRequestException("private");
                    if (question == "timeout")
                        throw new TimeoutException();
                    Assert.DoesNotContain(options?.Tools ?? [], t => t.Name == "CancelOrder");
                    if (!messages.Last().Text.Contains("next_speaker"))
                        return new(ChatRole.Assistant, answer);

                    var stalled = question == "stall";
                    var done = ++updates > 1 && !stalled;
                    return new(ChatRole.Assistant, System.Text.Json.JsonSerializer.Serialize(new
                    {
                        is_request_satisfied = new { reason = "Evidence checked", answer = done },
                        is_in_loop = new { reason = "Repeated lookup", answer = stalled },
                        is_progress_being_made = new { reason = "Checking references", answer = !stalled },
                        next_speaker = new { reason = "Policies", answer = "PolicyAgent" },
                        instruction_or_question = new { reason = "Verify", answer = "Check cancellation policies." }
                    }));
                }));
            }));
        using var client = host.CreateClient();
        using var response = await client.PostAsJsonAsync(MagenticUrl, new { orderId, question });
        Assert.Equal(expected, response.StatusCode);
        if (expected != HttpStatusCode.OK)
            return;

        var result = await response.Content.ReadFromJsonAsync<InvestigationResult>();
        Assert.True(searches > 0);
        Assert.Equal(question == "stall" ? new InvestigationResult(null, 1) : new InvestigationResult(answer, 0), result);
    }

    [LiveOllama]
    [Trait("Category", "Ollama")]
    public async Task LiveOllamaMagentic()
    {
        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services => services.AddScoped(_ => new Microsoft.Agents.AI.TextSearchProvider(
                (_, _) => Task.FromResult<IEnumerable<Microsoft.Agents.AI.TextSearchProvider.TextSearchResult>>([])))));
        using var client = host.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(6);
        using var response = await client.PostAsJsonAsync(MagenticUrl,
            new { orderId = 1, question = "What is my order status? Why has it not arrived? Can I cancel it? Report unknowns." });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<InvestigationResult>();
        Assert.False(result!.RequiresReview);
        Assert.True(result.Answer!.Contains("Pending", StringComparison.OrdinalIgnoreCase), result.Answer);
    }

    private const string GroupChatUrl = "/api/support/ollama/multi-agent/group-chat";

    [Theory]
    [InlineData(0, "APPROVED", HttpStatusCode.BadRequest, 0)]
    [InlineData(99, "APPROVED", HttpStatusCode.NotFound, 0)]
    [InlineData(1, "APPROVED", HttpStatusCode.OK, 2)]
    [InlineData(1, "REVISE: Missing date.", HttpStatusCode.OK, 4)]
    public async Task GroupChatOnlyPublishesApprovedAnswers(int orderId, string verdict, HttpStatusCode status, int expectedCalls)
    {
        var calls = 0;
        const string draft = "No delivery guarantee.";
        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services => services.AddScoped<IChatClient>(_ => new ScriptedClient((_, _) =>
                new(ChatRole.Assistant, ++calls % 2 == 1 ? draft : verdict)))));
        using var client = host.CreateClient();
        using var response = await client.PostAsJsonAsync(GroupChatUrl, new { orderId, question = "Guaranteed?" });
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(expectedCalls, calls);
        if (status == HttpStatusCode.OK)
        {
            var result = await response.Content.ReadFromJsonAsync<DeliveryReview>();
            Assert.Equal(verdict != "APPROVED", result!.RequiresReview);
            Assert.Equal(verdict == "APPROVED" ? draft : null, result.Answer);
        }
    }

    [LiveOllama]
    [Trait("Category", "Ollama")]
    public async Task LiveOllamaGroupChat()
    {
        var repository = new Repository();
        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services => services.AddSingleton<IOrderRepository>(repository)));
        using var client = host.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(10);
        using var response = await client.PostAsJsonAsync(GroupChatUrl,
            new { orderId = 1, question = "What is my requested delivery date? Include the date in yyyy-MM-dd format. Is it guaranteed?" });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<DeliveryReview>();
        Assert.Equal(1, repository.Reads);
        Assert.False(result!.RequiresReview);
        Assert.True(result.Answer!.Contains("2026-01-02") &&
            result.Answer.Contains("not guaranteed", StringComparison.OrdinalIgnoreCase), result.Answer);
    }

    [LiveOllama]
    [Trait("Category", "Ollama")]
    public async Task LiveOllamaHandoff()
    {
        var repository = new Repository();
        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services => services.AddSingleton<IOrderRepository>(repository)));
        using var client = host.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(6);
        var first = await AskHandoffAsync(client, "Please check my order status. Ask me for the order ID first.");
        Assert.Contains("order", first.Answer, StringComparison.OrdinalIgnoreCase);
        var second = await AskHandoffAsync(client, "My order ID is 1.", first.SessionId);
        Assert.Equal(first.SessionId, second.SessionId);
        Assert.Contains("Pending", second.Answer, StringComparison.OrdinalIgnoreCase);
        Assert.True(repository.Reads > 0);
    }

    private static async Task<AskSupportResponse> AskHandoffAsync(HttpClient client, string message, Guid? sessionId = null)
    {
        using var response = await client.PostAsJsonAsync(HandoffUrl, new { message, sessionId });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AskSupportResponse>())!;
    }

    private sealed class Repository : IOrderRepository
    {
        public int Reads { get; private set; }
        public Task<bool> SaveCancellationAsync(Order order, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(orderId == 1 ? new Order(1, 1, 1, new(2026, 1, 1), new(2026, 1, 2)) : null);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:ApplyMigrations", "false");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<ICustomerSupportAgent>(agent);
            services.AddKeyedSingleton<ICustomerSupportAgent>("Foundry", foundry);
            services.AddScoped<IOrderRepository, Repository>();
        });
    }

    private sealed class OfflineEmbeddings : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => throw new HttpRequestException("Offline");
    }

    [Theory]
    [InlineData("ollama", 1, HttpStatusCode.OK)]
    [InlineData("foundry", 1, HttpStatusCode.OK)]
    [InlineData("ollama", 0, HttpStatusCode.BadRequest)]
    [InlineData("foundry", -1, HttpStatusCode.BadRequest)]
    [InlineData("ollama", 2, HttpStatusCode.ServiceUnavailable)]
    [InlineData("foundry", 3, HttpStatusCode.GatewayTimeout)]
    [InlineData("foundry", 1, HttpStatusCode.OK, "multi-agent/cancellation")]
    [InlineData("foundry", 2, HttpStatusCode.ServiceUnavailable, "multi-agent/cancellation")]
    public async Task RunsCancellationInquiry(string provider, int orderId, HttpStatusCode expected,
        string path = "cancellation")
    {
        ScriptedClient Model(string name) => new((_, messages) =>
        {
            if (orderId == 2)
                throw new HttpRequestException("private");
            if (orderId == 3)
                throw new TimeoutException();

            var prompt = Assert.Single(messages, m => m.Role == ChatRole.User).Text;
            Assert.Contains("Pending", prompt);
            if (prompt.StartsWith("Order 1."))
                return new(ChatRole.Assistant, "Pending order");
            if (path == "multi-agent/cancellation")
                Assert.Contains("Order notes: Pending order", prompt);
            Assert.Contains("Policy search unavailable.", prompt);
            return new(ChatRole.Assistant, $"{name} requires confirmation");
        });

        using var host = WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services =>
            {
                services.AddSingleton(_ => new HttpClient(new OfflineEmbeddings()) { BaseAddress = new("http://test") });
                services.AddScoped<IChatClient>(_ => Model("ollama"));
                services.AddKeyedSingleton<IChatClient>("Foundry", (_, _) => Model("foundry"));
            }));
        using var client = host.CreateClient();
        var response = await client.PostAsJsonAsync($"/api/support/{provider}/workflows/{path}", new { orderId });
        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            var reply = await response.Content.ReadFromJsonAsync<CancellationInquiryResponse>();
            Assert.Equal(new CancellationInquiryResponse(orderId, $"{provider} requires confirmation"), reply);
        }
    }

    [Theory]
    [InlineData("ollama", true)]
    [InlineData("foundry", false)]
    public async Task ReturnsApprovalAndAcceptsDecision(string provider, bool approved)
    {
        using var client = CreateClient();
        var path = $"/api/support/{provider}";
        var start = await client.PostAsJsonAsync(path + "/ask", new { message = "cancel" });
        var reply = await start.Content.ReadFromJsonAsync<AskSupportResponse>();
        Assert.Null(reply!.Answer);
        var approval = Assert.Single(reply.Approvals!);
        Assert.Equal("CancelOrder", approval.FunctionName);
        var result = await client.PostAsJsonAsync(path + "/approvals",
            new { reply.SessionId, decisions = new[] { new { approval.ApprovalId, approved } } });
        result.EnsureSuccessStatusCode();
        var final = await result.Content.ReadFromJsonAsync<AskSupportResponse>();
        Assert.Equal(reply.SessionId, final!.SessionId);
        Assert.Equal(approved ? "Approved" : "Rejected", final.Answer);
        Assert.Null(provider == "ollama" ? foundry.Token : agent.Token);
    }

    [Fact]
    public async Task ApprovalEventTerminatesStream()
    {
        using var client = CreateClient();
        var result = await client.PostAsJsonAsync("/api/support/ollama/stream", new { message = "cancel" });
        var body = await result.Content.ReadAsStringAsync();
        Assert.Contains("approval_required", body);
        Assert.Contains("CancelOrder", body);
        Assert.DoesNotContain("done", body);
    }

    [Theory]
    [InlineData("Expired", 410)]
    [InlineData("Duplicate", 409)]
    [InlineData("Pending", 409)]
    [InlineData("Unknown", 404)]
    [InlineData("Incomplete", 400)]
    public async Task MapsApprovalErrors(string reason, int expected)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/support/ollama/approvals", new
        {
            sessionId = Guid.NewGuid(),
            decisions = new[] { new { approvalId = Guid.NewGuid(), approved = false, reason } }
        });
        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Fact]
    public async Task ApprovalRequiresExplicitDecision()
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/support/ollama/approvals", new
        {
            sessionId = Guid.NewGuid(),
            decisions = new[] { new { approvalId = Guid.NewGuid() } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(agent.Token);
    }

    [Fact]
    public async Task FoundryRouteUsesOnlyFoundry()
    {
        using var client = CreateClient();
        var result = await client.PostAsJsonAsync("/api/support/foundry/ask", new { message = "Hello" });
        result.EnsureSuccessStatusCode();
        Assert.NotNull(foundry.Token);
        Assert.Null(agent.Token);
    }

    [Fact]
    public async Task ValidRequestReturnsAnswer()
    {
        using var client = CreateClient();
        var result = await client.PostAsJsonAsync("/api/support/ollama/ask", new { message = "Hello" });
        result.EnsureSuccessStatusCode();
        var reply = await result.Content.ReadFromJsonAsync<AskSupportResponse>();
        Assert.Equal("Received Hello", reply!.Answer);
        Assert.NotEqual(Guid.Empty, reply.SessionId);

        var followUp = await client.PostAsJsonAsync("/api/support/ollama/ask",
            new { reply.SessionId, message = "And its date?" });
        Assert.Equal(reply.SessionId, (await followUp.Content.ReadFromJsonAsync<AskSupportResponse>())!.SessionId);
    }

    [Fact]
    public async Task UnknownSessionReturnsProblem()
    {
        using var client = CreateClient();
        var result = await client.PostAsJsonAsync("/api/support/foundry/ask",
            new { sessionId = Guid.Empty, message = "Hello" });
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{")]
    [InlineData("{\"message\":\"\"}")]
    [InlineData("{\"message\":\"  \"}")]
    [InlineData("{\"message\":null}")]
    public async Task InvalidInputReturnsProblem(string body)
    {
        using var client = CreateClient();
        var result = await client.PostAsync("/api/support/ollama/ask", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
        Assert.Null(agent.Token);
    }

    [Fact]
    public async Task OrdersBypassAgent()
    {
        using var client = CreateClient();
        var json = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/orders/1");
        Assert.Equal("Pending", json.GetProperty("status").GetString());
        var missing = await client.GetAsync("/api/orders/2");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType?.MediaType);
        Assert.Null(agent.Token);
    }

    [Fact]
    public async Task ForwardsToken()
    {
        using var source = new CancellationTokenSource();
        await new SupportController().AskOllama(agent, new("Hello"), source.Token);
        Assert.Equal(source.Token, agent.Token);
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("foundry")]
    public async Task StreamsOnlyFromSelectedProvider(string provider)
    {
        using var client = CreateClient();
        var url = $"/api/support/{provider}/stream";
        var sessionId = Guid.NewGuid();
        var response = await client.PostAsJsonAsync(url, new { message = "Hello", sessionId });
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"{{\"type\":\"delta\",\"text\":\"Received Hello\"}}\n{{\"type\":\"done\",\"sessionId\":\"{sessionId}\"}}\n",
            await response.Content.ReadAsStringAsync());
        Assert.NotNull((provider == "foundry" ? foundry : agent).Token);
        Assert.Null((provider == "foundry" ? agent : foundry).Token);

        var missing = await client.PostAsJsonAsync(url, new { message = "Hello", sessionId = Guid.Empty });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType?.MediaType);

        var failed = await client.PostAsJsonAsync(url, new { message = "fail" });
        Assert.Equal("{\"type\":\"delta\",\"text\":\"Received fail\"}\n{\"type\":\"error\",\"code\":\"stream_failed\"}\n",
            await failed.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("ollama")]
    [InlineData("foundry")]
    public async Task StructuredEndpointsReturnTypedAnswers(string provider)
    {
        using var client = CreateClient();
        var url = $"/api/support/{provider}/structured";
        var response = await client.PostAsJsonAsync(url, new { message = "Hello" });
        var reply = await response.Content.ReadFromJsonAsync<StructuredSupportReply>();
        Assert.Equal("Received Hello", reply!.Answer!.Message);
        var stream = await client.PostAsJsonAsync(url + "/stream", new { message = "Next", reply.SessionId });
        var lines = (await stream.Content.ReadAsStringAsync()).TrimEnd().Split('\n');
        var done = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(lines.Last());
        Assert.Equal(reply.SessionId, done.GetProperty("sessionId").GetGuid());
        Assert.Equal("Received Next", done.GetProperty("answer").GetProperty("message").GetString());
        Assert.Null((provider == "foundry" ? agent : foundry).Token);
    }
}
