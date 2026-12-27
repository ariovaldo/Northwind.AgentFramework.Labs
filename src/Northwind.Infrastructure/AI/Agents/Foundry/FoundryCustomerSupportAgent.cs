using System.ClientModel;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Application.AI.Agents;

namespace Northwind.Infrastructure.AI.Agents.Foundry;

internal sealed class FoundryCustomerSupportAgent(
    [FromKeyedServices("Foundry")] SupportAgentFactory factory,
    SupportAgentSessions sessions) : ICustomerSupportAgent
{
    private readonly AIAgent _agent = factory
        .CreateCustomerSupportAgent("FoundryCustomerSupportAgent");

    public async Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await sessions.RunAsync(_agent, message, sessionId, cancellationToken);
        }
        catch (Exception ex) when (ex is ClientResultException or AuthenticationFailedException)
        {
            throw new HttpRequestException("The Foundry model is unavailable.", ex);
        }
    }
}
