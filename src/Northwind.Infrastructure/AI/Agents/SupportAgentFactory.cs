using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Northwind.Infrastructure.AI.Instructions;
using Northwind.Infrastructure.AI.Tools;

namespace Northwind.Infrastructure.AI.Agents;

public sealed class SupportAgentFactory(
    IChatClient chatClient,
    OrderTools orderTools)
{
    public AIAgent CreateCustomerSupportAgent(string name = "CustomerSupportAgent")
    {
        return chatClient.AsAIAgent(
            name: name,
            description: "Helps customers with order-related questions.",
            instructions: CustomerSupportInstructions.Default,
            tools:
            [
                AIFunctionFactory.Create(orderTools.GetOrderStatusAsync),
                AIFunctionFactory.Create(orderTools.GetRequestedDeliveryDateAsync),
                AIFunctionFactory.Create(orderTools.GetOrderDetailsAsync)
            ]);
    }
}
