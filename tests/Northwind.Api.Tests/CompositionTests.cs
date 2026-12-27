using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Northwind.Application;
using Northwind.Application.AI.Agents;
using Northwind.Application.Orders;
using Northwind.Infrastructure;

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
