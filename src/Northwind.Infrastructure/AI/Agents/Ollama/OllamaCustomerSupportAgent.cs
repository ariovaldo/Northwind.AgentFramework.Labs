using Microsoft.Agents.AI;
using Northwind.Application.AI.Agents;
using OllamaSharp.Models.Exceptions;

namespace Northwind.Infrastructure.AI.Agents.Ollama;

internal sealed class OllamaCustomerSupportAgent(SupportAgentFactory factory) : ICustomerSupportAgent
{
    private readonly AIAgent _agent = factory.CreateCustomerSupportAgent();

    public async Task<string> AskAsync(string message, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _agent.RunAsync(message, cancellationToken: cancellationToken);
            return response.Text;
        }
        catch (Exception ex) when (ex is OllamaException or ModelDoesNotSupportToolsException)
        {
            throw new HttpRequestException("The configured model is unavailable.", ex);
        }
    }
}
