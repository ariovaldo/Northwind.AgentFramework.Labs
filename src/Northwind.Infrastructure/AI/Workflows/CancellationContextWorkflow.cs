using Microsoft.Agents.AI.Workflows;
using Microsoft.Data.SqlClient;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Knowledge;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.5 - Concurrent workflows run order and policy lookups in parallel and combine their results.
internal static class CancellationContextWorkflow
{
    // Groups order details with the policy search result.
    internal sealed record CancellationContext(OrderLookup Order, IReadOnlyList<PolicyMatch>? Policies);
    // Distinguishes an unavailable search from a search with no matches.
    internal sealed record PolicyLookup(IReadOnlyList<PolicyMatch>? Matches);

    // Builds a workflow that returns the combined order and policy context.
    public static Workflow Build(OrderService orders,
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search)
    {
        var (builder, combine) = CreateGraph(orders, search, forward: false);
        return builder.WithOutputFrom(combine).Build();
    }

    // Creates the policy search executor for the parallel branch.
    internal static ExecutorBinding BindPolicySearch(
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search)
    {
        async ValueTask<PolicyLookup> SearchAsync(int _, CancellationToken token)
        {
            try
            {
                return new(await search("Can I cancel my order?", 3, token));
            }
            catch (Exception ex) when (!token.IsCancellationRequested &&
                ex is HttpRequestException or SqlException or InvalidDataException or OperationCanceledException)
            {
                return new PolicyLookup(null);
            }
        }

        return ExecutorBindingExtensions.BindAsExecutor<int, PolicyLookup>(SearchAsync, "SearchPolicies");
    }

    // Connects the parallel lookups to the step that combines their results.
    internal static (WorkflowBuilder Builder, ExecutorBinding Combine) CreateGraph(OrderService orders,
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search,
        bool forward)
    {
        var start = ExecutorBindingExtensions.BindAsExecutor<int, int>(id => id, "Start");
        var order = OrderLookup.Bind(orders);
        var policies = BindPolicySearch(search);
        var combine = ExecutorBindingExtensions.BindExecutor<Combine>(
            (_, _) => ValueTask.FromResult(new Combine(forward)), "Combine");

        var builder = new WorkflowBuilder(start)
            .AddFanOutEdge(start, [order, policies])
            .AddFanInBarrierEdge([order, policies], combine);

        return (builder, combine);
    }

    // Waits for both branches before producing output.
    [SendsMessage(typeof(CancellationContext))]
    [YieldsOutput(typeof(CancellationContext))]
    private sealed class Combine(bool forward) : Executor<object>("Combine")
    {
        private OrderLookup? order;
        private PolicyLookup? policies;

        // Processes an incoming message and advances when the context is complete.
        public override async ValueTask HandleAsync(object message, IWorkflowContext context, CancellationToken cancellationToken)
        {
            if (message is OrderLookup lookup)
                order = lookup;
            else if (message is PolicyLookup policyLookup)
                policies = policyLookup;

            // Either branch can finish first. The context is complete only after both messages arrive.
            if (order is null || policies is null)
                return;

            var result = new CancellationContext(order, policies.Matches);
            if (forward)
                await context.SendMessageAsync(result, cancellationToken: cancellationToken);
            else
                await context.YieldOutputAsync(result, cancellationToken);
        }
    }
}
