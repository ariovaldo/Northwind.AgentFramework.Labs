using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Api.Contracts.Support;

// Tests MCP tool discovery and behavior when the server is unavailable.
public class McpSupportTests : WebApplicationFactory<Program>
{
    private const string Route = "/api/support/mcp/ollama/ask";
    private const string FoundryRoute = "/api/support/mcp/foundry/ask";
    private readonly McpHandler _server = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Database:ApplyMigrations", "false")
            .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
            .ConfigureServices(services =>
            {
                services.AddKeyedSingleton<HttpClient>("Mcp", (_, _) =>
                    new HttpClient(_server) { BaseAddress = new Uri("http://test/mcp") });
                services.AddScoped<IChatClient>(_ => StatusClient("Ollama"));
                services.AddKeyedSingleton<IChatClient>("Foundry", (_, _) => StatusClient("Foundry"));
            });
    }

    private static ScriptedClient StatusClient(string provider) => new((options, messages) =>
    {
        var tool = Assert.Single(options!.Tools!);
        Assert.Equal("GetOrderStatus", tool.Name);
        if (messages.Last().Role == ChatRole.User)
            return new(ChatRole.Assistant, [new FunctionCallContent("status", tool.Name,
                new Dictionary<string, object?> { ["orderId"] = 10248 })]);

        var result = Assert.Single(messages.Last().Contents.OfType<FunctionResultContent>());
        Assert.Equal("status", result.CallId);
        Assert.Contains("Shipped", JsonSerializer.Serialize(result.Result));
        return new(ChatRole.Assistant, $"{provider} returned Shipped");
    });

    [Theory]
    [InlineData(Route, "Ollama", FoundryRoute, "/api/support/ollama/ask")]
    [InlineData(FoundryRoute, "Foundry", Route, "/api/support/foundry/ask")]
    public async Task InvokesOnlyDiscoveredStatusAndIsolatesSessions(
        string route, string provider, string otherProviderRoute, string localRoute)
    {
        using var api = CreateClient();
        var response = await api.PostAsJsonAsync(route, new { message = "Status of order 10248?" });
        response.EnsureSuccessStatusCode();
        var reply = await response.Content.ReadFromJsonAsync<AskSupportResponse>();
        Assert.Equal($"{provider} returned Shipped", reply!.Answer);
        Assert.Equal(1, _server.Calls);

        var followUp = new { message = "Check again", reply.SessionId };
        var next = await api.PostAsJsonAsync(route, followUp);
        next.EnsureSuccessStatusCode();
        Assert.Equal(reply.SessionId, (await next.Content.ReadFromJsonAsync<AskSupportResponse>())!.SessionId);
        Assert.Equal(2, _server.Calls);
        var local = await api.PostAsJsonAsync(localRoute, followUp);
        Assert.Equal(HttpStatusCode.NotFound, local.StatusCode);
        var other = await api.PostAsJsonAsync(otherProviderRoute, followUp);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(2, _server.Calls);
    }

    [Theory]
    [InlineData(Route, true)]
    [InlineData(Route, false)]
    [InlineData(FoundryRoute, true)]
    [InlineData(FoundryRoute, false)]
    public async Task ReturnsUnavailableWithoutLocalFallback(string route, bool offline)
    {
        _server.Offline = offline;
        _server.IncludeStatus = false;
        using var api = CreateClient();
        var response = await api.PostAsJsonAsync(route, new { message = "Status of order 10248?" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, _server.Calls);
    }

    private sealed class McpHandler : HttpMessageHandler
    {
        public bool Offline { get; set; }
        public bool IncludeStatus { get; set; } = true;
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Offline)
                throw new HttpRequestException("MCP offline");

            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var method = body.GetProperty("method").GetString();
            object result;
            if (method == "server/discover")
                result = new { supportedVersions = new[] { "2026-07-28" }, capabilities = new { tools = new { } } };
            else if (method == "tools/list")
            {
                var names = IncludeStatus ? new[] { "CancelOrder", "GetOrderStatus" } : ["CancelOrder"];
                result = new { tools = names.Select(name => new { name, inputSchema = new { type = "object" } }) };
            }
            else
            {
                Assert.Equal("tools/call", method);
                var args = body.GetProperty("params");
                Assert.Equal("GetOrderStatus", args.GetProperty("name").GetString());
                Assert.Equal(10248, args.GetProperty("arguments").GetProperty("orderId").GetInt32());
                Calls++;
                result = new { content = new[] { new { type = "text", text = "Shipped" } } };
            }

            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { jsonrpc = "2.0", id = body.GetProperty("id"), result })
            };
        }
    }
}
