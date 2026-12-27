using Microsoft.Agents.AI;
using Microsoft.Extensions.Caching.Memory;
using Northwind.Application.AI.Agents;

namespace Northwind.Infrastructure.AI.Agents;

internal sealed class SupportAgentSessions(IMemoryCache cache)
{
    private sealed record Conversation(AgentSession Session)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    public async Task<SupportReply?> RunAsync(
        AIAgent agent, string message, Guid? sessionId, CancellationToken cancellationToken)
    {
        Guid id = sessionId ?? Guid.NewGuid();
        var key = (agent.Name, id);
        Conversation? conversation;
        if (sessionId is null)
        {
            conversation = new(await agent.CreateSessionAsync(cancellationToken));
        }
        else if (!cache.TryGetValue(key, out conversation) || conversation is null)
        {
            return null;
        }

        await conversation.Gate.WaitAsync(cancellationToken);
        try
        {
            var response = await agent.RunAsync(message, conversation.Session, cancellationToken: cancellationToken);
            if (sessionId is null)
            {
                cache.Set(key, conversation, new MemoryCacheEntryOptions()
                    .SetSlidingExpiration(TimeSpan.FromMinutes(30)));
            }

            return new SupportReply(id, response.Text);
        }
        finally
        {
            conversation.Gate.Release();
        }
    }
}