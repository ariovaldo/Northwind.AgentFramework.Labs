using Microsoft.Agents.AI.Workflows;
using Northwind.Application.Orders;
using Northwind.Domain.Orders;
using Northwind.Infrastructure.AI.Knowledge;
using Northwind.Infrastructure.AI.Workflows;
using static Northwind.Infrastructure.AI.Workflows.CancellationContextWorkflow;

// Tests parallel lookups and result isolation across workflow runs.
public class CancellationContextWorkflowTests
{
    [Fact]
    public async Task OrderFailurePreventsPartialOutput()
    {
        var repository = new AgentTests.Repository { ReadFailure = new InvalidOperationException("Offline") };
        var workflow = Build(new OrderService(repository), (_, _, _) => Task.FromResult<IReadOnlyList<PolicyMatch>>([]));

        await using var run = await InProcessExecution.Concurrent.RunAsync(workflow, 10249);

        Assert.Equal("GetOrder", Assert.Single(run.OutgoingEvents.OfType<ExecutorFailedEvent>()).ExecutorId);
        Assert.Empty(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
    }

    [Fact]
    public async Task ReusingTheGraphKeepsResultsSeparate()
    {
        var workflow = Build(new OrderService(new AgentTests.Repository()),
            (_, _, _) => Task.FromResult<IReadOnlyList<PolicyMatch>>([]));

        foreach (var id in new[] { 10248, 10249 })
        {
            await using var run = await InProcessExecution.Concurrent.RunAsync(workflow, id);
            var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
            Assert.Equal(id, Assert.IsType<CancellationContext>(output.Data).Order.OrderId);
        }
    }

    [Fact]
    public async Task BothLookupsStartBeforeEitherCanFinish()
    {
        var repository = new WaitingRepository();
        var match = new PolicyMatch("cancellation.md", "Pending orders", "Confirmation required.", 1);
        var workflow = Build(new OrderService(repository), async (_, _, token) =>
        {
            repository.SearchStarted.SetResult();
            await repository.ReadStarted.Task.WaitAsync(token);
            return [match];
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var run = await InProcessExecution.Concurrent.RunAsync(workflow, 10249, cancellationToken: timeout.Token);

        var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
        var result = Assert.IsType<CancellationContext>(output.Data);
        Assert.Equal(OrderStatus.Pending, result.Order.Details?.Status);
        Assert.Equal(match, Assert.Single(result.Policies!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DistinguishesUnavailableSearchFromNoMatches(bool offline)
    {
        var workflow = Build(new OrderService(new AgentTests.Repository()), (_, _, _) =>
            offline ? throw new HttpRequestException() : Task.FromResult<IReadOnlyList<PolicyMatch>>([]));

        await using var run = await InProcessExecution.Concurrent.RunAsync(workflow, 99999);

        var output = Assert.Single(run.OutgoingEvents.OfType<WorkflowOutputEvent>());
        var result = Assert.IsType<CancellationContext>(output.Data);
        Assert.Equal(99999, result.Order.OrderId);
        Assert.Null(result.Order.Details);
        if (offline)
            Assert.Null(result.Policies);
        else
            Assert.Empty(result.Policies!);
    }

    private sealed class WaitingRepository : IOrderRepository
    {
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SearchStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Order?> GetByIdAsync(int orderId, CancellationToken cancellationToken = default)
        {
            ReadStarted.SetResult();
            await SearchStarted.Task.WaitAsync(cancellationToken);
            return await new AgentTests.Repository().GetByIdAsync(orderId, cancellationToken);
        }

        public Task<bool> SaveCancellationAsync(Order order, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
