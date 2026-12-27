using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Northwind.Application.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Knowledge;
using CancellationContext = Northwind.Infrastructure.AI.Workflows.CancellationContextWorkflow.CancellationContext;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.6 - The support agent uses the context assembled in lesson 08.5.
internal sealed class CancellationSupportWorkflow(OrderService orders, PolicyIngestion policies,
    SupportAgentFactory factory) : ICancellationInquiry
{
    // Explains whether the order can be cancelled without modifying it.
    public Task<string> AskAsync(int orderId, CancellationToken cancellationToken)
        => RunAsync(Build(orders, policies.SearchAsync, factory.CreateCancellationSupportAgent()), orderId, cancellationToken);

    // Extracts the workflow answer and propagates execution failures.
    internal static async Task<string> RunAsync(Workflow workflow, int orderId, CancellationToken cancellationToken)
    {
        await using var run = await InProcessExecution.Concurrent.RunAsync(workflow, orderId,
            cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (run.OutgoingEvents.OfType<ExecutorFailedEvent>().FirstOrDefault() is { } failure)
        {
            if (failure.Data is OperationCanceledException or TimeoutException)
                throw new TimeoutException("Cancellation inquiry timed out.", failure.Data);

            throw new InvalidOperationException("Cancellation inquiry failed.", failure.Data);
        }

        var answer = run.OutgoingEvents.OfType<AgentResponseEvent>().SingleOrDefault()?.Response.Text
            ?? run.OutgoingEvents.OfType<WorkflowOutputEvent>().SingleOrDefault()?.Data as string;
        return !string.IsNullOrWhiteSpace(answer)
            ? answer
            : throw new InvalidDataException("Missing cancellation answer.");
    }

    // Connects the combined cancellation context to the support agent.
    public static Workflow Build(OrderService orders,
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search,
        AIAgent agent)
    {
        var (builder, combine) = CancellationContextWorkflow.CreateGraph(orders, search, forward: true);

        async ValueTask<string> ReplyAsync(CancellationContext context, CancellationToken token)
        {
            var session = await agent.CreateSessionAsync(token);
            var response = await agent.RunAsync(BuildPrompt(context), session, cancellationToken: token);
            return response.Text;
        }

        var support = ExecutorBindingExtensions.BindAsExecutor<CancellationContext, string>(ReplyAsync, "SupportAgent");
        return builder.AddEdge(combine, support).WithOutputFrom(support).Build();
    }

    // Combines the cancellation decision and available references in the agent prompt.
    internal static string BuildPrompt(CancellationContext context)
    {
        return $"""
            Can I cancel order {context.Order.OrderId}?
            Order lookup and decision: {Decision(context.Order)}
            Policy references:
            {References(context.Policies)}
            """;
    }

    // Derives cancellation guidance from the order details.
    internal static string Decision(OrderLookup order)
        => order.Details?.Status switch
        {
            OrderStatus.Pending => "Pending. Cancellation requires confirmation.",
            OrderStatus.Shipped => "Shipped. Cancellation is not allowed.",
            OrderStatus.Cancelled => "Already cancelled.",
            null => "Order not found.",
            _ => "Cancellation eligibility unknown."
        };

    // Formats the available cancellation policy evidence.
    internal static string References(IReadOnlyList<PolicyMatch>? policies)
        => policies switch
        {
            null => "Policy search unavailable.",
            [] => "No matching policies found.",
            var matches => string.Join("\n", matches.Select(p => $"[{p.DocumentId}] {p.Context}: {p.Content}"))
        };
}
