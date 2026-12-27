using System.ClientModel;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;
using Northwind.Application.AI.Agents;

namespace Northwind.Infrastructure.AI.Agents.Foundry;

// Handles support requests using the model deployed in Foundry.
internal sealed class FoundryCustomerSupportAgent(
    [FromKeyedServices("Foundry")] SupportAgentFactory factory,
    SupportAgentSessions sessions) : ICustomerSupportAgent
{
    private const string AgentName = "FoundryCustomerSupportAgent";
    private readonly AIAgent _agent = factory.CreateCustomerSupportAgent(AgentName);

    // Starts or continues a conversation and returns null for an unknown session.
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

    // Resumes the session with decisions for pending tool calls.
    public Task<SupportReply?> DecideAsync(Guid sessionId, ApprovalDecision[] decisions, CancellationToken cancellationToken)
        => sessions.DecideAsync(factory.CreateCustomerSupportAgent(AgentName, includePolicies: false),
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
