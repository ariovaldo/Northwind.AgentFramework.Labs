using Microsoft.Agents.AI;
using Northwind.Application.AI.Agents;
using OllamaSharp.Models.Exceptions;

namespace Northwind.Infrastructure.AI.Agents.Ollama;

// Handles support requests using the configured Ollama model.
internal sealed class OllamaCustomerSupportAgent(
    SupportAgentFactory factory,
    SupportAgentSessions sessions) : ICustomerSupportAgent
{
    private readonly AIAgent _agent = factory.CreateCustomerSupportAgent();

    // Starts or continues a conversation and returns null for an unknown session.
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

    // Resumes the session with decisions for pending tool calls.
    public Task<SupportReply?> DecideAsync(Guid sessionId, ApprovalDecision[] decisions, CancellationToken cancellationToken)
        => sessions.DecideAsync(factory.CreateCustomerSupportAgent(includePolicies: false),
            sessionId, decisions, cancellationToken);

    // Streams assistant text and returns session information at the end of the turn.
    public IAsyncEnumerable<SupportReply> StreamAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        => sessions.StreamAsync(_agent, message, sessionId, cancellationToken);

    // Requests a typed answer or the approvals needed to complete it.
    public Task<StructuredSupportReply?> AskStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        => sessions.RunStructuredAsync(_agent, message, sessionId, cancellationToken);

    // Streams reply fragments and returns the validated result at the end of the turn.
    public IAsyncEnumerable<SupportReply> StreamStructuredAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
        => sessions.StreamAsync(_agent, message, sessionId, cancellationToken, structured: true);
}
