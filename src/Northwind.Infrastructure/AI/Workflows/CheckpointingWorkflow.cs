using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.8 - Checkpointing lets the workflow resume without fetching the order again.
internal sealed class CheckpointingWorkflow(OrderService orders, AIAgent agent, CheckpointManager manager)
{
    // Starts a run and persists checkpoints.
    public ValueTask<Run> RunAsync(int orderId, CancellationToken cancellationToken = default)
        => InProcessExecution.RunAsync(Build(), orderId, manager, cancellationToken: cancellationToken);

    // Continues execution from a saved checkpoint.
    public ValueTask<Run> ResumeAsync(CheckpointInfo checkpoint, CancellationToken cancellationToken = default)
        => InProcessExecution.ResumeAsync(Build(), checkpoint, manager, cancellationToken);

    // Builds a workflow with separate lookup and response steps for checkpoint recovery.
    private Workflow Build()
    {
        async ValueTask<string> ReplyAsync(OrderLookup order, CancellationToken token)
        {
            if (order.Details is null)
                return $"Order {order.OrderId} not found";

            var prompt = $"Report only the status of order {order.OrderId}: {order.Details.Status}.";
            var session = await agent.CreateSessionAsync(token);
            var response = await agent.RunAsync(prompt, session, cancellationToken: token);
            return response.Text;
        }

        var lookup = OrderLookup.Bind(orders);
        var support = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, string>(ReplyAsync, "SupportAgent");
        return new WorkflowBuilder(lookup)
            .AddEdge(lookup, support)
            .WithOutputFrom(support)
            .Build();
    }
}
