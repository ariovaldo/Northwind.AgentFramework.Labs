using System.Diagnostics;
using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Specialized.Magentic;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.MultiAgent.Magentic;
using Northwind.Infrastructure.AI.Tools;

// Tests delegation and replanning when tracking data is unavailable.
public class OrderInvestigationTests
{
    [Fact]
    public async Task ManagerDelegatesStatusAndReportsMissingTracking()
    {
        var repository = new AgentTests.Repository();
        var calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            Assert.DoesNotContain(options?.Tools ?? [], t => t.Name == "CancelOrder");
            switch (++calls)
            {
                case 1: return new(ChatRole.Assistant, "Order 10248 has no carrier tracking.");
                case 2: return new(ChatRole.Assistant, "Check shipment status.");
                case 3: return Progress(false);
                case 4:
                    Assert.Contains(options!.Tools!, t => t.Name == "GetOrderStatus");
                    return new(ChatRole.Assistant, [new FunctionCallContent("status", "GetOrderStatus",
                        new Dictionary<string, object?>())]);
                case 5:
                    var result = Assert.Single(messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
                    return new(ChatRole.Assistant, result.Result!.ToString());
                case 6:
                    Assert.Contains(messages, m => m.Text.Contains("Shipped"));
                    return Progress(true);
                case 7: return new(ChatRole.Assistant, "Shipped. Carrier tracking unavailable.");
                default: throw new InvalidOperationException(messages.Last().Text);
            }
        });
        var trace = await RunAsync(client, repository);
        Assert.Equal(1, trace.Plans);
        Assert.Equal("OrderAgent", trace.Progress.First().Speaker);
        Assert.True(trace.Progress.Last().Satisfied);
        Assert.Equal("Shipped. Carrier tracking unavailable.", trace.Answer);
        Assert.Equal(1, repository.Reads);
    }

    [Fact]
    public async Task RecordsPlanningAndStallsOnTheCurrentActivity()
    {
        using var activity = new Activity("test").Start();
        using var client = new ScriptedClient((_, messages) => messages.Last().Text.Contains("next_speaker")
            ? Progress(false, stalled: true)
            : new(ChatRole.Assistant, "Carrier tracking unavailable."));
        var orders = new OrderService(new AgentTests.Repository());
        var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await new OrderInvestigation(orders, factory).AskAsync(10248, "Where is my order?", timeout.Token);

        Assert.Contains(activity.Events, e => e.Name == "magentic.plan_created");
        Assert.Single(activity.Events, e => e.Name == "magentic.replanned");
        var progress = activity.Events.First(e => e.Name == "magentic.progress").Tags.ToDictionary();
        Assert.Equal("OrderAgent", progress["magentic.next_speaker"]);
        Assert.Equal(true, progress["magentic.is_in_loop"]);
        Assert.Equal(false, progress["magentic.is_progress_being_made"]);
        Assert.Equal(false, progress["magentic.is_request_satisfied"]);
        Assert.Equal(1, activity.GetTagItem("magentic.replan_count"));
        Assert.Equal(true, activity.GetTagItem("magentic.requires_review"));
    }

    [Fact]
    public async Task ReplansWhenTheCarrierHasNoTrackingData()
    {
        var repository = new AgentTests.Repository();
        using var client = new ScriptedClient((_, messages) =>
        {
            if (messages.Last().Text.Contains("next_speaker"))
                return Progress(false, stalled: true);
            return new(ChatRole.Assistant, "Carrier tracking unavailable.");
        });
        var trace = await RunAsync(client, repository);
        Assert.Equal(1, trace.Replans);
        Assert.True(trace.Progress.Count(p => p.Replans == 0 && !p.Advancing) >= 2);
        Assert.All(trace.Progress, p => Assert.False(p.Satisfied));
    }

    private sealed class Trace
    {
        public int Plans;
        public int Replans;
        public string? Answer;
        public List<(int Replans, string? Speaker, bool Advancing, bool Satisfied)> Progress { get; } = [];
    }

    private static async Task<Trace> RunAsync(IChatClient client, AgentTests.Repository repository)
    {
        var factory = AgentTests.CreateFactory(client, new OrderTools(new OrderService(repository)), AgentTests.Conversation());
        var workflow = OrderInvestigation.Build(factory, 10248);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        List<ChatMessage> input = [new(ChatRole.User, "Was order 10248 shipped? Why has it not arrived?")];
        await using var run = await InProcessExecution.RunStreamingAsync(workflow, input, cancellationToken: timeout.Token);
        Assert.True(await run.TrySendMessageAsync(new TurnToken(emitEvents: true)));
        var trace = new Trace();
        await foreach (var evt in run.WatchStreamAsync(timeout.Token))
        {
            switch (evt)
            {
                case MagenticPlanCreatedEvent:
                    trace.Plans++;
                    break;
                case MagenticReplannedEvent:
                    trace.Replans++;
                    break;
                case MagenticProgressLedgerUpdatedEvent update:
                    var ledger = update.ProgressLedger;
                    trace.Progress.Add((trace.Replans, ledger.NextSpeaker, ledger.IsProgressBeingMade, ledger.IsRequestSatisfied));
                    break;
                case WorkflowOutputEvent { Data: List<ChatMessage> output }:
                    trace.Answer = output.Last().Text;
                    break;
                case WorkflowErrorEvent error:
                    throw error.Exception!;
            }
        }
        return trace;
    }

    private static ChatMessage Progress(bool done, bool stalled = false)
        => new(ChatRole.Assistant, JsonSerializer.Serialize(new
        {
            is_request_satisfied = new { reason = "Status", answer = done },
            is_in_loop = new { reason = "Repeated lookup", answer = stalled },
            is_progress_being_made = new { reason = "Status lookup", answer = !stalled },
            next_speaker = new { reason = "Order status", answer = "OrderAgent" },
            instruction_or_question = new { reason = "Verify shipment", answer = "Check order 10248." }
        }));
}
