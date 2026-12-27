using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Northwind.Application.AI.Agents;
using Northwind.Infrastructure.AI.Instructions;

namespace Northwind.Infrastructure.AI.Agents;

internal sealed class SupportAgentSessions(IMemoryCache cache)
{
    private sealed record Conversation(AgentSession Session)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    private async Task<Conversation?> OpenAsync(AIAgent agent, Guid? sessionId, CancellationToken cancellationToken)
    {
        if (sessionId is null)
        {
            return new(await agent.CreateSessionAsync(cancellationToken));
        }

        return cache.Get<Conversation>((agent.Name, sessionId.Value));
    }

    private void Save(string? name, Guid id, Conversation conversation)
        => cache.Set((name, id), conversation, new MemoryCacheEntryOptions()
            .SetSlidingExpiration(TimeSpan.FromMinutes(30)));

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    private static ChatClientAgentRunOptions StructuredOptions() => new()
    {
        ChatOptions = new ChatOptions { Instructions = CustomerSupportInstructions.Structured }
    };

    private static CustomerSupportResponse Validate(CustomerSupportResponse? result)
    {
        if (result is null || string.IsNullOrWhiteSpace(result.Message) ||
            result.Orders is null || result.FollowUpSuggestions is null ||
            result.Orders.Any(o => o is null || o.OrderId <= 0 || o.Status is not ("Pending" or "Shipped") ||
                o.RequestedDeliveryDate == default) ||
            result.FollowUpSuggestions.Any(string.IsNullOrWhiteSpace))
        {
            throw new JsonException("Invalid support response.");
        }

        return result;
    }

    public Task<SupportReply?> RunAsync(
        AIAgent agent, string message, Guid? sessionId, CancellationToken cancellationToken)
        => RunAsync<SupportReply>(agent, sessionId, async (id, session) =>
        {
            var response = await agent.RunAsync(message, session, cancellationToken: cancellationToken);
            return new(id, response.Text);
        }, cancellationToken);

    public Task<StructuredSupportReply?> RunStructuredAsync(
        AIAgent agent, string message, Guid? sessionId, CancellationToken cancellationToken)
        => RunAsync<StructuredSupportReply>(agent, sessionId, async (id, session) =>
        {
            var response = await agent.RunAsync<CustomerSupportResponse>(
                message, session, JsonOptions, StructuredOptions(), cancellationToken);
            return new(id, Validate(response.Result));
        }, cancellationToken);

    private async Task<T?> RunAsync<T>(
        AIAgent agent, Guid? sessionId, Func<Guid, AgentSession, Task<T>> run, CancellationToken cancellationToken)
        where T : class
    {
        Guid id = sessionId ?? Guid.NewGuid();
        var conversation = await OpenAsync(agent, sessionId, cancellationToken);
        if (conversation is null)
        {
            return null;
        }

        await conversation.Gate.WaitAsync(cancellationToken);
        try
        {
            var response = await run(id, conversation.Session);
            if (sessionId is null)
            {
                Save(agent.Name, id, conversation);
            }

            return response;
        }
        finally
        {
            conversation.Gate.Release();
        }
    }

    public async IAsyncEnumerable<SupportReply> StreamAsync(
        AIAgent agent, string message, Guid? sessionId, [EnumeratorCancellation] CancellationToken cancellationToken,
        bool structured = false)
    {
        var conversation = await OpenAsync(agent, sessionId, cancellationToken);
        if (conversation is null)
        {
            yield break;
        }

        Guid id = sessionId ?? Guid.NewGuid();
        await conversation.Gate.WaitAsync(cancellationToken);
        CustomerSupportResponse? result = null;
        try
        {
            List<AgentResponseUpdate>? updates = structured ? [] : null;
            var options = structured ? StructuredOptions() : null;
            if (options is not null)
            {
                options.ResponseFormat = ChatResponseFormat.ForJsonSchema<CustomerSupportResponse>(JsonOptions);
            }
            ChatRole role = ChatRole.Assistant;
            await foreach (var update in agent.RunStreamingAsync(message, conversation.Session, options, cancellationToken))
            {
                updates?.Add(update);
                role = update.Role ?? role;
                if (role != ChatRole.Assistant)
                {
                    continue;
                }

                foreach (var content in update.Contents.OfType<TextContent>())
                {
                    if (content.Text.Length > 0)
                    {
                        yield return new SupportReply(id, content.Text);
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (updates is not null)
            {
                var response = new AgentResponse<CustomerSupportResponse>(updates.ToAgentResponse(), JsonOptions);
                result = Validate(response.Result);
            }

            if (sessionId is null)
            {
                Save(agent.Name, id, conversation);
            }
        }
        finally
        {
            conversation.Gate.Release();
        }

        // Even a successful turn without text must identify its session.
        yield return new SupportReply(id, string.Empty, result);
    }
}
