using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Application.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;

namespace Northwind.Infrastructure.AI.MultiAgent.GroupChat;

// Lesson 09.3 - Each of the two drafts gets its own review.
internal sealed class DeliveryGroupChat(OrderService orders, SupportAgentFactory factory) : IDeliveryReview
{
    // Returns null for a missing order and releases an answer only after approval.
    public async Task<DeliveryReview?> AskAsync(int orderId, string question, CancellationToken cancellationToken)
    {
        var order = await orders.GetOrderDetailsAsync(orderId, cancellationToken);
        if (order is null)
            return null;

        var facts = JsonSerializer.Serialize(new
        {
            order.OrderId,
            Status = order.Status.ToString(),
            RequestedDeliveryDate = DateOnly.FromDateTime(order.RequestedDeliveryDate),
            order.ShippedDate,
            Question = question
        });
        var writer = factory.CreateDeliveryWriter();
        var reviewer = factory.CreateDeliveryReviewer();

        bool Approved(ChatMessage? last) => last?.AuthorName == reviewer.Name && last?.Text.Trim() == "APPROVED";

        var workflow = AgentWorkflowBuilder.CreateGroupChatBuilderWith(agents =>
            new RoundRobinGroupChatManager(agents, (_, history, _) =>
                ValueTask.FromResult(Approved(history.LastOrDefault()))) { MaximumIterationCount = 4 })
            .AddParticipants([writer, reviewer])
            .Build();

        List<ChatMessage> input = [new(ChatRole.User, facts)];
        await using var run = await InProcessExecution.RunStreamingAsync(workflow, input, cancellationToken: cancellationToken);
        if (!await run.TrySendMessageAsync(new TurnToken(emitEvents: true)))
            throw new InvalidOperationException("Could not start delivery review.");

        await foreach (var evt in run.WatchStreamAsync(cancellationToken))
        {
            if (evt is WorkflowErrorEvent error)
                throw error.Exception ?? new InvalidOperationException("Delivery review failed.");
            if (evt is WorkflowOutputEvent output && output.Data is List<ChatMessage> history)
            {
                if (history.Count >= 2 && Approved(history[^1]) && history[^2].AuthorName == writer.Name &&
                    !string.IsNullOrWhiteSpace(history[^2].Text))
                    return new(history[^2].Text);

                return new(null);
            }
        }
        throw new InvalidOperationException("Missing delivery review.");
    }
}
