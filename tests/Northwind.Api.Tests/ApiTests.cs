using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Api.Contracts.Support;
using Northwind.Api.Controllers;
using Northwind.Application.AI.Agents;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;

public class ApiTests : WebApplicationFactory<Program>
{
    private sealed class FakeAgent : ICustomerSupportAgent
    {
        public CancellationToken? Token { get; private set; }

        public Task<string> AskAsync(string message, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            return Task.FromResult("Received " + message);
        }
    }

    private readonly FakeAgent agent = new();
    private readonly FakeAgent foundry = new();

    private sealed class Repository : IOrderRepository
    {
        public Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
            => Task.FromResult(orderId == 1 ? new Order(1, 1, 1, new(2026, 1, 1), new(2026, 1, 2)) : null);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<ICustomerSupportAgent>(agent);
            services.AddKeyedSingleton<ICustomerSupportAgent>("Foundry", foundry);
            services.AddScoped<IOrderRepository, Repository>();
        });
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
        Assert.Equal("Received Hello", (await result.Content.ReadFromJsonAsync<AskSupportResponse>())!.Answer);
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
}
