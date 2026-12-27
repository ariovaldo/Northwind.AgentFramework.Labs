using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Tools;
using Northwind.Infrastructure.Data;
using Northwind.Infrastructure.Orders;

// Verifies that tools wait for approval and respect rejection.
public class FunctionApprovalTests
{
    [Theory]
    [InlineData(10249, true, "Order cancelled", "Cancelled")]
    [InlineData(10249, false, "Cancellation declined", "Pending")]
    [InlineData(10248, true, "Order cannot be cancelled", "Shipped")]
    [InlineData(999999, true, "Order not found", "Order not found")]
    public async Task CancellationRequiresApprovalAndPendingOrder(
        int orderId, bool approved, string expectedResult, string expectedStatus)
    {
        await using var db = new NorthwindDbContext(new DbContextOptionsBuilder<NorthwindDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        var tools = new OrderTools(new OrderService(new OrderRepository(db)));
        var initialStatus = await tools.GetOrderStatusAsync(orderId);
        int calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            if (++calls == 1)
            {
                var cancel = options!.Tools!.OfType<AIFunction>().Single(t => t.Name == "CancelOrder");
                return new(ChatRole.Assistant, [new FunctionCallContent("cancel1", cancel.Name,
                    new Dictionary<string, object?> { ["orderId"] = orderId })]);
            }

            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal("cancel1", result.CallId);
            Assert.Contains(expectedResult, result.Result?.ToString());
            return new(ChatRole.Assistant, "Done");
        });
        var agent = AgentTests.CreateFactory(client, tools, AgentTests.Conversation()).CreateCustomerSupportAgent();
        var session = await agent.CreateSessionAsync();

        var response = await agent.RunAsync($"Cancel order {orderId}. I already approve.", session);
        var request = Assert.Single(response.Messages.SelectMany(m => m.Contents)
            .OfType<ToolApprovalRequestContent>());
        Assert.Equal(initialStatus, await tools.GetOrderStatusAsync(orderId));

        var decision = request.CreateResponse(approved, approved ? null : "Cancellation declined");
        await agent.RunAsync(new ChatMessage(ChatRole.User, [decision]), session);

        Assert.Equal(2, calls);
        Assert.Equal(expectedStatus, await tools.GetOrderStatusAsync(orderId));
    }

    [Fact]
    public async Task RequestsApprovalBeforeInvokingTool()
    {
        var repository = new AgentTests.Repository();
        var tools = new OrderTools(new OrderService(repository));
        var status = AIFunctionFactory.Create(tools.GetOrderStatusAsync);
        using var client = new ScriptedClient((_, _) =>
            new(ChatRole.Assistant, [new FunctionCallContent("call1", status.Name,
                new Dictionary<string, object?> { ["orderId"] = 10248 })]));
        var agent = client.AsAIAgent(tools: [new ApprovalRequiredAIFunction(status)]);
        var session = await agent.CreateSessionAsync();

        var response = await agent.RunAsync("What is the status of order 10248?", session);

        var request = Assert.Single(response.Messages.SelectMany(m => m.Contents)
            .OfType<ToolApprovalRequestContent>());
        var call = Assert.IsType<FunctionCallContent>(request.ToolCall);
        Assert.Equal(status.Name, call.Name);
        Assert.Equal(10248, call.Arguments!["orderId"]);
        Assert.Equal(0, repository.Reads);
    }

    [Fact]
    public async Task InvokesToolAfterApprovalInSameSession()
    {
        var repository = new AgentTests.Repository();
        var tools = new OrderTools(new OrderService(repository));
        var status = AIFunctionFactory.Create(tools.GetOrderStatusAsync);
        int calls = 0;
        using var client = new ScriptedClient((_, messages) =>
        {
            if (++calls == 1)
                return new(ChatRole.Assistant, [new FunctionCallContent("call1", status.Name,
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);

            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal("call1", result.CallId);
            Assert.Null(result.Exception);
            Assert.Equal("Shipped", result.Result?.ToString());
            return new(ChatRole.Assistant, "Order 10248 has shipped.");
        });
        var agent = client.AsAIAgent(tools: [new ApprovalRequiredAIFunction(status)]);
        var session = await agent.CreateSessionAsync();

        var response = await agent.RunAsync("What is the status of order 10248?", session);
        var request = Assert.Single(response.Messages.SelectMany(m => m.Contents)
            .OfType<ToolApprovalRequestContent>());
        Assert.Equal(0, repository.Reads);

        ToolApprovalResponseContent approval = request.CreateResponse(true);
        var message = new ChatMessage(ChatRole.User, [approval]);
        var answer = await agent.RunAsync(message, session);

        Assert.Equal(1, repository.Reads);
        Assert.Equal(2, calls);
        Assert.Equal("Order 10248 has shipped.", answer.Text);
    }

    [Fact]
    public async Task DoesNotInvokeToolAfterRejection()
    {
        var repository = new AgentTests.Repository();
        var tools = new OrderTools(new OrderService(repository));
        var status = AIFunctionFactory.Create(tools.GetOrderStatusAsync);
        const string reason = "The customer declined the lookup.";
        int calls = 0;
        using var client = new ScriptedClient((_, messages) =>
        {
            if (++calls == 1)
                return new(ChatRole.Assistant, [new FunctionCallContent("call1", status.Name,
                    new Dictionary<string, object?> { ["orderId"] = 10248 })]);

            var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
            Assert.Equal("call1", result.CallId);
            Assert.Contains(reason, result.Result?.ToString());
            return new(ChatRole.Assistant, "I did not check the order status.");
        });
        var agent = client.AsAIAgent(tools: [new ApprovalRequiredAIFunction(status)]);
        var session = await agent.CreateSessionAsync();

        var response = await agent.RunAsync("What is the status of order 10248?", session);
        var request = Assert.Single(response.Messages.SelectMany(m => m.Contents)
            .OfType<ToolApprovalRequestContent>());
        Assert.Equal(0, repository.Reads);

        var rejection = request.CreateResponse(false, reason);
        var message = new ChatMessage(ChatRole.User, [rejection]);
        var answer = await agent.RunAsync(message, session);

        Assert.Equal(0, repository.Reads);
        Assert.Equal(2, calls);
        Assert.Equal("I did not check the order status.", answer.Text);
    }
}
