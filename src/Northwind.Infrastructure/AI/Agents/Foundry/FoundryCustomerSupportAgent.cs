using System.ClientModel;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Application.AI.Agents;
using Northwind.Infrastructure.AI.Tools;

namespace Northwind.Infrastructure.AI.Agents.Foundry;

internal sealed class FoundryCustomerSupportAgent(
    [FromKeyedServices("Foundry")] IChatClient client,
    OrderTools tools) : ICustomerSupportAgent
{
    private readonly AIAgent _agent = new SupportAgentFactory(client, tools)
        .CreateCustomerSupportAgent("FoundryCustomerSupportAgent");

    public async Task<string> AskAsync(string message, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _agent.RunAsync(message, cancellationToken: cancellationToken);
            return response.Text;
        }
        catch (Exception ex) when (ex is ClientResultException or AuthenticationFailedException)
        {
            throw new HttpRequestException("The Foundry model is unavailable.", ex);
        }
    }
}
