using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Infrastructure.AI.Agents;

namespace Northwind.Infrastructure.AI.MultiAgent.Handoff;

// Lesson 09.2 - Handoff lets each specialist return the conversation to triage.
internal static class SupportHandoff
{
    // Builds the graph of permitted handoffs.
    internal static Workflow Build(SupportAgentFactory factory)
    {
        var triage = factory.CreateTriageAgent();
        var orders = factory.CreateHandoffOrderAgent();
        var delivery = factory.CreateDeliveryAgent();
        var policies = factory.CreateHandoffPolicyAgent();

        return AgentWorkflowBuilder.CreateHandoffBuilderWith(triage)
            .WithHandoff(triage, orders, "Order status and shipment status")
            .WithHandoff(triage, delivery, "Requested delivery dates")
            .WithHandoff(triage, policies, "Cancellation policies")
            .WithHandoffs([orders, delivery, policies], triage, "Route a change of topic")
            .EnableReturnToPrevious()
            .Build();
    }

    // Starts or continues a conversation and returns null for an unknown session.
    internal static async Task<string> AskAsync(StreamingRun run, string input, CancellationToken cancellationToken)
    {
        if (!await run.TrySendMessageAsync(new ChatMessage(ChatRole.User, input)) ||
            !await run.TrySendMessageAsync(new TurnToken(emitEvents: true)))
            throw new InvalidOperationException("The handoff conversation is closed.");

        // The limit applies to the entire question, including internal workflow steps.
        const int maxSteps = 12;
        var steps = 0;
        string? answer = null;
        await foreach (var evt in run.WatchStreamAsync(cancellationToken))
        {
            if (evt is WorkflowErrorEvent error)
                throw error.Exception ?? new InvalidOperationException("Handoff failed.");
            if (evt is SuperStepCompletedEvent && ++steps > maxSteps)
                throw new InvalidOperationException("Handoff step limit exceeded.");
            if (evt is WorkflowOutputEvent output && output.Data is List<ChatMessage> messages)
                answer = messages.LastOrDefault()?.Text;
        }

        return answer ?? throw new InvalidOperationException("No handoff response.");
    }
}
