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

    public Task<SupportReply?> DecideAsync(Guid sessionId, ApprovalDecision[] decisions, CancellationToken cancellationToken)
        => sessions.DecideAsync(_agent, sessionId, decisions, cancellationToken);

    public IAsyncEnumerable<SupportReply> StreamAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        => sessions.StreamAsync(_agent, message, sessionId, cancellationToken);

    public Task<StructuredSupportReply?> AskStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        => sessions.RunStructuredAsync(_agent, message, sessionId, cancellationToken);

    public IAsyncEnumerable<SupportReply> StreamStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        => sessions.StreamAsync(_agent, message, sessionId, cancellationToken, structured: true);
}
