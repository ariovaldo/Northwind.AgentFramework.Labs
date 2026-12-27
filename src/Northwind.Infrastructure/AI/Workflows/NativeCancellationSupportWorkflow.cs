using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Knowledge;
using CancellationContext = Northwind.Infrastructure.AI.Workflows.CancellationContextWorkflow.CancellationContext;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.6 - The agent participates directly in the graph as an executor.
internal static class NativeCancellationSupportWorkflow
{
    // Connects the prepared turn directly to the agent executor.
    public static Workflow Build(OrderService orders,
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search,
        AIAgent agent)
    {
        var (builder, combine) = CancellationContextWorkflow.CreateGraph(orders, search, forward: true);
        var prepare = ExecutorBindingExtensions.BindExecutor<PrepareTurn>(
            (_, _) => ValueTask.FromResult(new PrepareTurn()), "PrepareTurn");
        var support = agent.BindAsExecutor(new AIAgentHostOptions { EmitAgentResponseEvents = true });

        return builder.AddEdge(combine, prepare)
            .AddEdge(prepare, support)
            .WithOutputFrom(support)
            .Build();
    }

    // Converts cancellation context into input for the support agent.
    [SendsMessage(typeof(ChatMessage))]
    [SendsMessage(typeof(TurnToken))]
    private sealed class PrepareTurn() : Executor<CancellationContext>("PrepareTurn")
    {
        // Processes an incoming message and advances when the context is complete.
        public override async ValueTask HandleAsync(CancellationContext message, IWorkflowContext context,
            CancellationToken cancellationToken)
        {
            var prompt = CancellationSupportWorkflow.BuildPrompt(message);
            await context.SendMessageAsync(new ChatMessage(ChatRole.User, prompt), cancellationToken: cancellationToken);
            await context.SendMessageAsync(new TurnToken(emitEvents: false), cancellationToken: cancellationToken);
        }
    }
}
