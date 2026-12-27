using Microsoft.Agents.AI;
using Northwind.Application.AI.Agents;
using OllamaSharp.Models.Exceptions;

namespace Northwind.Infrastructure.AI.Agents.Ollama;

internal sealed class OllamaCustomerSupportAgent(
    SupportAgentFactory factory,
    SupportAgentSessions sessions) : ICustomerSupportAgent
{
    private readonly AIAgent _agent = factory.CreateCustomerSupportAgent();

    public async Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await sessions.RunAsync(_agent, message, sessionId, cancellationToken);
        }
        catch (Exception ex) when (ex is OllamaException or ModelDoesNotSupportToolsException)
        {
            throw new HttpRequestException("The configured model is unavailable.", ex);
        }
    }
}
