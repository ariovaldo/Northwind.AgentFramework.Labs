using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Northwind.Application.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Agents;
using Northwind.Infrastructure.AI.Knowledge;
using PolicyLookup = Northwind.Infrastructure.AI.Workflows.CancellationContextWorkflow.PolicyLookup;

namespace Northwind.Infrastructure.AI.Workflows;

// Lesson 08.7 - Two specialists work in parallel before the support agent answers.
internal sealed class MultiAgentCancellationWorkflow(OrderService orders, PolicyIngestion policies,
    SupportAgentFactory factory) : ICancellationInquiry
{
    // Pairs the order lookup with the order specialist's notes.
    private sealed record OrderAnalysis(OrderLookup Order, string Notes);
    // Carries the policy analysis to the summary step.
    private sealed record PolicyAnalysis(string Notes);

    // Explains whether the order can be cancelled without modifying it.
    public Task<string> AskAsync(int orderId, CancellationToken cancellationToken)
        => CancellationSupportWorkflow.RunAsync(Build(orders, policies.SearchAsync, factory), orderId, cancellationToken);

    // Connects parallel specialist analyses to the support agent.
    internal static Workflow Build(OrderService orders,
        Func<string, int, CancellationToken, Task<IReadOnlyList<PolicyMatch>>> search, SupportAgentFactory factory)
    {
        var orderAgent = factory.CreateOrderAgent();
        var policyAgent = factory.CreatePolicyAgent();

        async ValueTask<OrderAnalysis> AnalyzeOrderAsync(OrderLookup order, CancellationToken token)
        {
            if (order.Details is null)
                return new(order, "Order not found.");

            var prompt = $"Order {order.OrderId}. Status: {order.Details.Status}. Shipped date: {order.Details.ShippedDate:yyyy-MM-dd}.";
            return new(order, await AnalyzeAsync(orderAgent, prompt, token));
        }

        async ValueTask<PolicyAnalysis> AnalyzePoliciesAsync(PolicyLookup lookup, CancellationToken token)
        {
            var references = CancellationSupportWorkflow.References(lookup.Matches);
            return new(lookup.Matches is { Count: > 0 }
                ? await AnalyzeAsync(policyAgent, references, token)
                : references);
        }

        var start = ExecutorBindingExtensions.BindAsExecutor<int, int>(id => id, "Start");
        var order = OrderLookup.Bind(orders);
        var policies = CancellationContextWorkflow.BindPolicySearch(search);
        var operational = ExecutorBindingExtensions.BindAsExecutor<OrderLookup, OrderAnalysis>(AnalyzeOrderAsync, "OrderAgent");
        var policy = ExecutorBindingExtensions.BindAsExecutor<PolicyLookup, PolicyAnalysis>(AnalyzePoliciesAsync, "PolicyAgent");
        var combine = ExecutorBindingExtensions.BindExecutor<Combine>(
            (_, _) => ValueTask.FromResult(new Combine()), "Combine");
        var support = factory.CreateCancellationSummaryAgent()
            .BindAsExecutor(new AIAgentHostOptions { EmitAgentResponseEvents = true });

        return new WorkflowBuilder(start)
            .AddFanOutEdge(start, [order, policies])
            .AddEdge(order, operational)
            .AddEdge(policies, policy)
            .AddFanInBarrierEdge([operational, policy], combine)
            .AddEdge(combine, support)
            .WithOutputFrom(support)
            .Build();
    }

    // Requests a specialist analysis and requires a nonempty reply.
    private static async Task<string> AnalyzeAsync(AIAgent agent, string prompt, CancellationToken token)
    {
        var session = await agent.CreateSessionAsync(token);
        var response = await agent.RunAsync(prompt, session, cancellationToken: token);
        return !string.IsNullOrWhiteSpace(response.Text)
            ? response.Text
            : throw new InvalidDataException("Missing specialist analysis.");
    }

    // Waits for both branches before producing output.
    [SendsMessage(typeof(ChatMessage))]
    [SendsMessage(typeof(TurnToken))]
    private sealed class Combine() : Executor<object>("Combine")
    {
        private OrderAnalysis? order;
        private PolicyAnalysis? policies;

        // Processes an incoming message and advances when the context is complete.
        public override async ValueTask HandleAsync(object message, IWorkflowContext context, CancellationToken cancellationToken)
        {
            if (message is OrderAnalysis operational)
                order = operational;
            else if (message is PolicyAnalysis policy)
                policies = policy;

            // Either branch can finish first. The context is complete only after both messages arrive.
            if (order is null || policies is null)
                return;

            var prompt = $"""
                Can I cancel order {order.Order.OrderId}?
                Business decision: {CancellationSupportWorkflow.Decision(order.Order)}
                Order notes: {order.Notes}
                Policy notes: {policies.Notes}
                """;
            await context.SendMessageAsync(new ChatMessage(ChatRole.User, prompt), cancellationToken: cancellationToken);
            await context.SendMessageAsync(new TurnToken(emitEvents: false), cancellationToken: cancellationToken);
        }
    }
}
