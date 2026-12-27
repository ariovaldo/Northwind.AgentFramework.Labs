using System.ClientModel.Primitives;
using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Options;
using Northwind.Application.AI.Agents;
using Northwind.Application.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Agents.Foundry;
using Northwind.Infrastructure.AI.Agents.Ollama;
using Northwind.Infrastructure.AI.Configuration;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.AI.Middleware;
using Northwind.Infrastructure.AI.MultiAgent.GroupChat;
using Northwind.Infrastructure.AI.MultiAgent.Handoff;
using Northwind.Infrastructure.AI.MultiAgent.Magentic;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.AI.Workflows;
using Northwind.Infrastructure.Data;
using Northwind.Infrastructure.Orders;
using OllamaSharp;
using OpenAI;
using OpenAI.Chat;

namespace Northwind.Infrastructure;

// Configures external integrations and database initialization.
public static class DependencyInjection
{
    // Applies pending migrations in a dedicated service scope.
    public static async Task ApplyMigrationsAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NorthwindDbContext>();
        await db.Database.MigrateAsync();
    }

    // Registers persistence services, AI providers and support workflows.
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<NorthwindDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("Northwind")
                ?? throw new InvalidOperationException("Set ConnectionStrings__Northwind.")));
        services.AddScoped<IOrderRepository, OrderRepository>();

        services.AddOptions<OllamaOptions>()
            .Bind(configuration.GetSection(OllamaOptions.SectionName))
            .Validate(o => Uri.TryCreate(o.Endpoint, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0, "Invalid Ollama endpoint.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ModelName), "Ollama model required.")
            .Validate(o => o.TimeoutSeconds is > 0 and <= 3600, "Ollama timeout must be 1-3600 seconds.")
            .ValidateOnStart();

        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
            return new HttpClient(new HttpClientHandler { MaxConnectionsPerServer = 1, AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(settings.Endpoint),
                Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds)
            };
        });

        services.AddScoped<IChatClient>(sp => new OllamaApiClient(
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<IOptions<OllamaOptions>>().Value.ModelName));

        foreach (var provider in new[] { OllamaOptions.SectionName, FoundryOptions.SectionName })
        {
            services.AddOptions<ConversationOptions>(provider)
                .Configure(o => o.HistoryStrategy = provider == OllamaOptions.SectionName
                    ? "SlidingWindow" : "Summarization")
                .Bind(configuration.GetSection($"{provider}:Conversation"))
                .Validate(o => o.HistoryStrategy is "SlidingWindow" or "Summarization",
                    $"{provider}:Conversation HistoryStrategy must be SlidingWindow or Summarization.")
                .Validate(o => o.MaxMessages > 0, $"{provider}:Conversation MaxMessages must be positive.")
                .ValidateOnStart();
        }

        services.AddScoped<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
            new OllamaApiClient(sp.GetRequiredService<HttpClient>(), "qwen3-embedding:0.6b"));
        services.AddScoped(sp => new PolicyIngestion(
            configuration.GetConnectionString("Northwind")
                ?? throw new InvalidOperationException("Set ConnectionStrings__Northwind."),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>()));
        services.AddScoped(sp => PolicyContext.Create(
            sp.GetRequiredService<PolicyIngestion>().SearchAsync,
            sp.GetRequiredService<ILogger<PolicyIngestion>>()));

        services.AddMemoryCache();
        services.AddSingleton<SupportAgentSessions>();
        services.AddKeyedSingleton<ISupportInquiry, HandoffInquiry>("HandoffOllama");
        services.AddScoped<IDeliveryReview, DeliveryGroupChat>();
        services.AddScoped<IOrderInvestigation, OrderInvestigation>();
        services.AddScoped<OrderTools>();
        services.AddScoped<AgentMiddleware>();
        services.AddScoped<FunctionCallingMiddleware>();
        services.AddScoped<ChatClientMiddleware>();
        services.AddScoped(sp => CreateSupportAgentFactory(
            sp, sp.GetRequiredService<IChatClient>(), OllamaOptions.SectionName));
        services.AddScoped<ICustomerSupportAgent, OllamaCustomerSupportAgent>();
        services.AddScoped<ICancellationInquiry, CancellationSupportWorkflow>();
        services.AddKeyedSingleton<HttpClient>("Mcp", (_, _) =>
            new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(configuration["AI:Mcp:Endpoint"] ?? "http://127.0.0.1:5090/mcp")
            });
        services.AddKeyedScoped<ISupportInquiry>("Mcp", (sp, _) => new McpOrderInquiry(
            sp.GetRequiredKeyedService<HttpClient>("Mcp"),
            sp.GetRequiredService<SupportAgentFactory>(),
            sp.GetRequiredService<SupportAgentSessions>(),
            "McpOrderStatusAgent"));

        services.AddOptions<FoundryOptions>()
            .Bind(configuration.GetSection(FoundryOptions.SectionName))
            .Validate(o => Uri.TryCreate(o.Endpoint, UriKind.Absolute, out var uri)
                && uri.Scheme == "https" && uri.UserInfo.Length == 0
                && uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase),
                "Invalid Foundry endpoint.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Deployment), "Foundry deployment required.")
            .ValidateOnStart();

        services.AddKeyedSingleton<IChatClient>("Foundry", (sp, _) =>
        {
            var settings = sp.GetRequiredService<IOptions<FoundryOptions>>().Value;
            var policy = new BearerTokenPolicy(new DefaultAzureCredential(), "https://ai.azure.com/.default");
            var options = new OpenAIClientOptions { Endpoint = new Uri(settings.Endpoint) };
#pragma warning disable OPENAI001 // The SDK marks the Entra authentication overload as experimental.
            return new ChatClient(settings.Deployment, policy, options).AsIChatClient();
#pragma warning restore OPENAI001
        });
        services.AddKeyedScoped("Foundry", (sp, key) => CreateSupportAgentFactory(
            sp, sp.GetRequiredKeyedService<IChatClient>(key), FoundryOptions.SectionName));
        services.AddKeyedScoped<ICustomerSupportAgent, FoundryCustomerSupportAgent>("Foundry");
        services.AddKeyedScoped<ICancellationInquiry>("MultiAgentFoundry", (sp, _) => new MultiAgentCancellationWorkflow(
            sp.GetRequiredService<OrderService>(),
            sp.GetRequiredService<PolicyIngestion>(),
            sp.GetRequiredKeyedService<SupportAgentFactory>("Foundry")));
        services.AddKeyedScoped<ICancellationInquiry>("Foundry", (sp, _) => new CancellationSupportWorkflow(
            sp.GetRequiredService<OrderService>(),
            sp.GetRequiredService<PolicyIngestion>(),
            sp.GetRequiredKeyedService<SupportAgentFactory>("Foundry")));
        services.AddKeyedScoped<ISupportInquiry>("McpFoundry", (sp, _) => new McpOrderInquiry(
            sp.GetRequiredKeyedService<HttpClient>("Mcp"),
            sp.GetRequiredKeyedService<SupportAgentFactory>("Foundry"),
            sp.GetRequiredService<SupportAgentSessions>(),
            "FoundryMcpOrderStatusAgent"));
        return services;
    }

    // Builds the agent factory with services for the selected provider.
    private static SupportAgentFactory CreateSupportAgentFactory(
        IServiceProvider sp, IChatClient client, string sectionName) => new(
            client,
            sp.GetRequiredService<OrderTools>(),
            sp.GetRequiredService<IOptionsSnapshot<ConversationOptions>>().Get(sectionName),
            sp.GetRequiredService<AgentMiddleware>(),
            sp.GetRequiredService<FunctionCallingMiddleware>(),
            sp.GetRequiredService<ChatClientMiddleware>(),
            sp.GetRequiredService<TextSearchProvider>());
}
