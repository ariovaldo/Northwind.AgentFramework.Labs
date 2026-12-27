using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Northwind.Infrastructure.AI.Middleware;

// Instruments both streaming and non-streaming agent turns.
public sealed class AgentMiddleware(ILogger<AgentMiddleware> logger)
{
    // Tracks agent execution until the turn completes.
    public async Task<AgentResponse> RunAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session,
        AgentRunOptions? options,
        AIAgent innerAgent,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Agent {AgentName} started", innerAgent.Name);
        try
        {
            var response = await innerAgent.RunAsync(messages, session, options, cancellationToken);
            return response;
        }
        finally
        {
            logger.LogInformation("Agent {AgentName} ended", innerAgent.Name);
        }
    }

    // Tracks execution while forwarding agent updates.
    public async IAsyncEnumerable<AgentResponseUpdate> RunStreamingAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session,
        AgentRunOptions? options,
        AIAgent innerAgent,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        logger.LogInformation("Agent {AgentName} stream started", innerAgent.Name);
        try
        {
            await foreach (var update in innerAgent.RunStreamingAsync(messages, session, options, cancellationToken))
                yield return update;
        }
        finally
        {
            logger.LogInformation("Agent {AgentName} stream ended", innerAgent.Name);
        }
    }
}
