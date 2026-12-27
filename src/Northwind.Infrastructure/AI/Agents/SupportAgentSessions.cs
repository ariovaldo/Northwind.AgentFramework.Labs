using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Northwind.Application.AI.Agents;
using Northwind.Infrastructure.AI.Instructions;

namespace Northwind.Infrastructure.AI.Agents;

// Manages each conversation's history and approvals in memory.
internal sealed class SupportAgentSessions(IMemoryCache cache, ILogger<SupportAgentSessions>? logger = null,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // Links a public approval ID to the original tool request.
    private sealed record Pending(Guid Id, ToolApprovalRequestContent Request);

    // Groups session state with pending and closed approvals.
    private sealed record Conversation(AgentSession Session)
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public Pending[] Pending { get; set; } = [];
        public DateTimeOffset ExpiresAt { get; set; }
        public bool Structured { get; set; }
        public Dictionary<Guid, ApprovalError> Closed { get; } = [];
    }

    // Expires overdue requests and blocks new turns while decisions are pending.
    private void CheckPending(Conversation conversation, bool deciding)
    {
        if (conversation.Pending.Length == 0)
            return;

        if (_clock.GetUtcNow() >= conversation.ExpiresAt)
        {
            foreach (var item in conversation.Pending)
                conversation.Closed[item.Id] = ApprovalError.Expired;
            logger?.LogInformation("Expired {Count} tool approvals", conversation.Pending.Length);
            conversation.Pending = [];
        }
        else if (!deciding)
        {
            throw new ApprovalException(ApprovalError.Pending);
        }
    }

    // Assigns IDs to tool calls and saves the response format needed to resume the turn.
    private ToolApproval[]? Capture(Conversation conversation, IEnumerable<ToolApprovalRequestContent> requests,
        bool structured)
    {
        var pending = requests.Select(r => new Pending(Guid.NewGuid(), r)).ToArray();
        if (pending.Length == 0)
            return null;

        var approvals = pending.Select(item =>
        {
            var call = (FunctionCallContent)item.Request.ToolCall;
            Dictionary<string, object?> arguments = call.Arguments is null ? [] : new Dictionary<string, object?>(call.Arguments);
            return new ToolApproval(item.Id, call.Name, arguments);
        }).ToArray();
        conversation.Pending = pending;
        conversation.Structured = structured;
        conversation.ExpiresAt = _clock.GetUtcNow().AddMinutes(5);
        logger?.LogInformation("Requested {Count} tool approvals", pending.Length);
        return approvals;
    }

    // Creates a conversation or looks up an existing session in the agent's cache.
    private async Task<Conversation?> OpenAsync(AIAgent agent, Guid? sessionId, CancellationToken cancellationToken)
    {
        if (sessionId is null)
        {
            return new(await agent.CreateSessionAsync(cancellationToken));
        }

        return cache.Get<Conversation>((agent.Name, sessionId.Value));
    }

    // Caches the conversation with a sliding expiration.
    private void Save(string? name, Guid id, Conversation conversation)
        => cache.Set((name, id), conversation, new MemoryCacheEntryOptions()
            .SetSlidingExpiration(TimeSpan.FromMinutes(30)));

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    // Configures the JSON schema for structured support replies.
    private static ChatClientAgentRunOptions StructuredOptions() => new()
    {
        ChatOptions = new ChatOptions { Instructions = CustomerSupportInstructions.Structured },
        ResponseFormat = ChatResponseFormat.ForJsonSchema<CustomerSupportResponse>(JsonOptions)
    };

    // Rejects incomplete replies and orders with invalid statuses or dates.
    private static CustomerSupportResponse Validate(CustomerSupportResponse? result)
    {
        if (result is null || string.IsNullOrWhiteSpace(result.Message) ||
            result.Orders is null || result.FollowUpSuggestions is null ||
            result.Orders.Any(o => o is null || o.OrderId <= 0 || o.Status is not ("Pending" or "Shipped" or "Cancelled") ||
                o.RequestedDeliveryDate == default) ||
            result.FollowUpSuggestions.Any(string.IsNullOrWhiteSpace))
        {
            throw new JsonException("Invalid support response.");
        }

        return result;
    }

    // Runs a turn and returns the reply or pending approval requests.
    public Task<SupportReply?> RunAsync(
        AIAgent agent, string message, Guid? sessionId, CancellationToken cancellationToken)
        => RunAsync(agent, sessionId, message, null, false, cancellationToken);

    // Runs a turn with the support schema and preserves any approval requests.
    public async Task<StructuredSupportReply?> RunStructuredAsync(
        AIAgent agent, string message, Guid? sessionId, CancellationToken cancellationToken)
    {
        var reply = await RunAsync(agent, sessionId, message, null, true, cancellationToken);
        return reply is null ? null : new(reply.SessionId, reply.Result, reply.Approvals);
    }

    // Resumes the session with decisions for pending tool calls.
    public Task<SupportReply?> DecideAsync(AIAgent agent, Guid sessionId, ApprovalDecision[] decisions,
        CancellationToken cancellationToken)
        => RunAsync(agent, sessionId, null, decisions, false, cancellationToken);

    // Validates the entire batch before converting decisions into agent messages.
    private ChatMessage[] Resolve(Conversation conversation, ApprovalDecision[] decisions)
    {
        var byId = new Dictionary<Guid, ApprovalDecision>();
        foreach (var decision in decisions)
        {
            if (conversation.Closed.TryGetValue(decision.ApprovalId, out var error))
                throw new ApprovalException(error);
            if (!conversation.Pending.Any(p => p.Id == decision.ApprovalId))
                throw new ApprovalException(ApprovalError.Unknown);
            if (!byId.TryAdd(decision.ApprovalId, decision))
                throw new ApprovalException(ApprovalError.Duplicate);
        }
        if (byId.Count == 0 || byId.Count != conversation.Pending.Length)
            throw new ApprovalException(ApprovalError.Incomplete);

        // Match the original tool call order even if the client submits decisions in a different order.
        var messages = conversation.Pending.Select(item =>
        {
            var decision = byId[item.Id];
            var response = item.Request.CreateResponse(decision.Approved, decision.Reason);
            logger?.LogInformation("Tool approval granted: {Approved}", decision.Approved);
            conversation.Closed[item.Id] = ApprovalError.Duplicate;
            return new ChatMessage(ChatRole.User, [response]);
        }).ToArray();
        conversation.Pending = [];
        return messages;
    }

    // Runs a turn and returns the reply or pending approval requests.
    private async Task<SupportReply?> RunAsync(AIAgent agent, Guid? sessionId, string? message,
        ApprovalDecision[]? decisions, bool structured, CancellationToken cancellationToken)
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
            CheckPending(conversation, decisions is not null);
            if (decisions is not null)
                structured = conversation.Structured;
            ChatMessage[] input = decisions is null
                ? [new ChatMessage(ChatRole.User, message!)]
                : Resolve(conversation, decisions);
            var response = await agent.RunAsync(input, conversation.Session,
                structured ? StructuredOptions() : null, cancellationToken);
            var approvals = Capture(conversation,
                response.Messages.SelectMany(m => m.Contents).OfType<ToolApprovalRequestContent>(), structured);
            var result = structured && approvals is null
                ? Validate(new AgentResponse<CustomerSupportResponse>(response, JsonOptions).Result)
                : null;
            if (sessionId is null)
            {
                Save(agent.Name, id, conversation);
            }

            return new(id, approvals is null ? response.Text : string.Empty, result, approvals);
        }
        finally
        {
            conversation.Gate.Release();
        }
    }

    // Streams assistant text and returns session information at the end of the turn.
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
        ToolApproval[]? approvals;
        try
        {
            CheckPending(conversation, false);
            var requests = new List<ToolApprovalRequestContent>();
            List<AgentResponseUpdate>? updates = structured ? [] : null;
            var options = structured ? StructuredOptions() : null;
            ChatRole role = ChatRole.Assistant;
            await foreach (var update in agent.RunStreamingAsync(message, conversation.Session, options, cancellationToken))
            {
                updates?.Add(update);
                requests.AddRange(update.Contents.OfType<ToolApprovalRequestContent>());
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
            approvals = Capture(conversation, requests, structured);
            if (updates is not null && approvals is null)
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
        yield return new SupportReply(id, string.Empty, result, approvals);
    }
}
