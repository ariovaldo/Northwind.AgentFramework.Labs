using System.Net.Http.Json;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Northwind.Api.Contracts.Support;
using Northwind.Application;
using Northwind.Application.AI.Agents;
using Northwind.Application.Orders;
using Northwind.Infrastructure;

// Tests provider configuration, service isolation and failure handling.
public class CompositionTests
{
    // Start the host directly so disposal cannot hide the validation error.
    private static async Task<OptionsValidationException> InvalidSettingsAsync(string key, string value)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Development
        });
        builder.Configuration["ConnectionStrings:Northwind"] = "Server=localhost;Database=Northwind";
        builder.Configuration[key] = value;
        builder.Services.AddApplication().AddInfrastructure(builder.Configuration);
        using var host = builder.Build();
        return await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Theory]
    [InlineData("Endpoint", "http://example.services.ai.azure.com/openai/v1/")]
    [InlineData("Endpoint", "https://example.org/openai/v1/")]
    [InlineData("Deployment", " ")]
    public async Task RejectsInvalidFoundrySettingsAtStartup(string key, string value)
    {
        var error = await InvalidSettingsAsync($"AI:Foundry:{key}", value);
        Assert.Contains("Foundry", error.Message);
    }

    [Theory]
    [InlineData("Ollama", "HistoryStrategy", "Unknown")]
    [InlineData("Foundry", "MaxMessages", "0")]
    public async Task RejectsInvalidConversationSettingsAtStartup(string provider, string key, string value)
    {
        var error = await InvalidSettingsAsync($"AI:{provider}:Conversation:{key}", value);
        Assert.Contains($"{provider}:Conversation", error.Message);
    }

    [Fact]
    public async Task AskRoutesUseTheirOwnChatClients()
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Database:ApplyMigrations", "false")
                .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind")
                .ConfigureServices(services =>
                {
                    services.AddScoped(_ => new TextSearchProvider((_, _) =>
                        Task.FromResult<IEnumerable<TextSearchProvider.TextSearchResult>>([])));
                    services.AddScoped<IChatClient>(_ => new ScriptedClient((_, _) => new(ChatRole.Assistant, "ollama")));
                    services.AddKeyedSingleton<IChatClient>("Foundry", (_, _) =>
                        new ScriptedClient((_, _) => new(ChatRole.Assistant, "foundry")));
                }));
        using var client = app.CreateClient();
        foreach (var provider in new[] { "ollama", "foundry" })
        {
            using var response = await client.PostAsJsonAsync($"/api/support/{provider}/ask", new { message = "Hello" });
            response.EnsureSuccessStatusCode();
            var reply = await response.Content.ReadFromJsonAsync<AskSupportResponse>();
            Assert.Equal(provider, reply!.Answer);
        }
    }

    [Fact]
    public async Task ExposesOpenApiAndIsolatesAgentScopes()
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Database:ApplyMigrations", "false")
                .UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind"));
        using var client = app.CreateClient();
        var schema = await client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("/api/support/ollama/ask", schema);
        Assert.Contains("/api/support/foundry/ask", schema);
        Assert.Contains("/api/orders/{orderId}", schema);

        using var first = app.Services.CreateScope();
        using var second = app.Services.CreateScope();
        var one = first.ServiceProvider;
        var two = second.ServiceProvider;
        var ollamaClient = one.GetRequiredService<IChatClient>();
        Assert.Same(ollamaClient, one.GetRequiredService<IChatClient>());
        Assert.NotSame(ollamaClient, two.GetRequiredService<IChatClient>());
        Assert.Same(one.GetRequiredKeyedService<IChatClient>("Foundry"), two.GetRequiredKeyedService<IChatClient>("Foundry"));
        var agent = one.GetRequiredService<ICustomerSupportAgent>();
        var foundry = one.GetRequiredKeyedService<ICustomerSupportAgent>("Foundry");
        Assert.NotSame(agent, foundry);
        Assert.NotSame(foundry, two.GetRequiredKeyedService<ICustomerSupportAgent>("Foundry"));
        Assert.Same(agent, one.GetRequiredService<ICustomerSupportAgent>());
        Assert.NotSame(agent, two.GetRequiredService<ICustomerSupportAgent>());
        Assert.NotSame(one.GetRequiredService<IOrderRepository>(), two.GetRequiredService<IOrderRepository>());
        Assert.Same(one.GetRequiredService<HttpClient>(), two.GetRequiredService<HttpClient>());
    }
}
