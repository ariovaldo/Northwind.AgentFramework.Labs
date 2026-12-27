using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Northwind.Infrastructure.AI.Configuration;
using Northwind.Infrastructure.AI.Instructions;
using Northwind.Infrastructure.AI.Middleware;
using Northwind.Infrastructure.AI.Tools;

namespace Northwind.Infrastructure.AI.Agents;

public sealed class SupportAgentFactory(
    IChatClient chatClient,
    OrderTools orderTools,
    ConversationOptions settings,
    AgentMiddleware middleware,
    FunctionCallingMiddleware functionMiddleware,
    ChatClientMiddleware chatMiddleware,
    TextSearchProvider? policies = null)
{
    public AIAgent CreateCustomerSupportAgent(string name = "CustomerSupportAgent", bool includePolicies = true)
    {
        var client = chatClient.AsBuilder()
            .UseOpenTelemetry(sourceName: Observability.DependencyInjection.ChatSource)
            .Use(chatMiddleware.InvokeAsync)
            .Build();

        return client.AsAIAgent(new ChatClientAgentOptions
        {
            Name = name,
            Description = "Helps customers with Northwind orders and policies.",
            AIContextProviders = includePolicies && policies is not null ? [policies] : [],
            ChatHistoryProvider = new InMemoryChatHistoryProvider(new InMemoryChatHistoryProviderOptions
            {
#pragma warning disable MEAI001 // Both native history reducers are experimental in Microsoft.Extensions.AI 10.11.1.
                ChatReducer = settings.HistoryStrategy == "Summarization"
                    ? new SummarizingChatReducer(chatClient, settings.MaxMessages, threshold: 0)
                    : new MessageCountingChatReducer(settings.MaxMessages)
#pragma warning restore MEAI001
            }),
            ChatOptions = new ChatOptions
            {
                Instructions = CustomerSupportInstructions.Default,
                Tools =
                [
                    AIFunctionFactory.Create(orderTools.GetOrderStatusAsync),
                    AIFunctionFactory.Create(orderTools.GetRequestedDeliveryDateAsync),
                    AIFunctionFactory.Create(orderTools.GetOrderDetailsAsync),
                    new ApprovalRequiredAIFunction(AIFunctionFactory.Create(orderTools.CancelOrderAsync))
                ]
            }
        }).AsBuilder()
            .UseOpenTelemetry(sourceName: Observability.DependencyInjection.AgentSource)
            .Use(runFunc: middleware.RunAsync, runStreamingFunc: middleware.RunStreamingAsync)
            .Use(functionMiddleware.InvokeAsync)
            .Build();
    }
}
