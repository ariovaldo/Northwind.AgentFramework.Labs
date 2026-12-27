using System.Diagnostics;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Specialized.Magentic;
using Microsoft.Extensions.AI;
using Northwind.Application.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;

namespace Northwind.Infrastructure.AI.MultiAgent.Magentic;

// Lesson 09.4 - The manager selects specialists based on investigation progress.
internal sealed class OrderInvestigation(OrderService orders, SupportAgentFactory factory) : IOrderInvestigation
{
    // Investigates the question and reports how often the plan changed.
    public async Task<InvestigationResult?> AskAsync(int orderId, string question, CancellationToken cancellationToken)
    {
        var order = await orders.GetOrderDetailsAsync(orderId, cancellationToken);
        if (order is null)
            return null;

        var task = $"""
            Investigate Northwind order {order.OrderId}. Status: {order.Status}.
            Requested delivery date: {order.RequestedDeliveryDate:yyyy-MM-dd} (not guaranteed).
            No carrier tracking is available. Report missing evidence; do not speculate.
            Check cancellation references with PolicyAgent if requested. No changes are allowed.
            Customer question: {question}
            """;
        List<ChatMessage> input = [new(ChatRole.User, task)];
        await using var run = await InProcessExecution.RunStreamingAsync(Build(factory, orderId), input, cancellationToken: cancellationToken);
        if (!await run.TrySendMessageAsync(new TurnToken(emitEvents: true)))
            throw new InvalidOperationException("Could not start investigation.");

        var activity = Activity.Current;
        var replans = 0;
        var satisfied = false;
        string? answer = null;
        await foreach (var evt in run.WatchStreamAsync(cancellationToken))
        {
            switch (evt)
            {
                case MagenticPlanCreatedEvent:
                    activity?.AddEvent(new ActivityEvent("magentic.plan_created"));
                    break;
                case MagenticReplannedEvent:
                    replans++;
                    satisfied = false;
                    activity?.AddEvent(new ActivityEvent("magentic.replanned"));
                    break;
                case MagenticProgressLedgerUpdatedEvent update:
                    var ledger = update.ProgressLedger;
                    satisfied = ledger.IsRequestSatisfied;
                    activity?.AddEvent(new ActivityEvent("magentic.progress", tags: new ActivityTagsCollection
                    {
                        ["magentic.next_speaker"] = ledger.NextSpeaker,
                        ["magentic.is_request_satisfied"] = satisfied,
                        ["magentic.is_in_loop"] = ledger.IsInLoop,
                        ["magentic.is_progress_being_made"] = ledger.IsProgressBeingMade
                    }));
                    break;
                case WorkflowOutputEvent { Data: List<ChatMessage> output }:
                    answer = output.LastOrDefault()?.Text;
                    break;
                case WorkflowErrorEvent error:
                    throw error.Exception ?? new InvalidOperationException("Investigation failed.");
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var result = new InvestigationResult(satisfied && !string.IsNullOrWhiteSpace(answer) ? answer : null, replans);
        activity?.SetTag("magentic.replan_count", replans);
        activity?.SetTag("magentic.requires_review", result.RequiresReview);
        return result;
    }

    // Builds the investigation graph for the manager and order specialists.
    internal static Workflow Build(SupportAgentFactory factory, int orderId)
        => AgentWorkflowBuilder.CreateMagenticBuilderWith(factory.CreateInvestigationManager())
            .AddParticipants([
                factory.CreateInvestigationOrderAgent(orderId),
                factory.CreateInvestigationDeliveryAgent(orderId),
                factory.CreateInvestigationPolicyAgent()
            ])
            .RequirePlanSignoff(false)
            .WithMaxRounds(6)
            .WithMaxStalls(2)
            .WithMaxResets(1)
            .Build();
}
