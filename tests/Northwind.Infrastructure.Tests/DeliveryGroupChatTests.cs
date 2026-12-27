using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.MultiAgent.GroupChat;
using Northwind.Infrastructure.AI.Tools;

// Verifies that only the reviewer can release the latest draft.
public class DeliveryGroupChatTests
{
    [Theory]
    [InlineData("APPROVED", 2)]
    [InlineData("REVISE: Remove the guarantee.", 4)]
    [InlineData("NOT APPROVED", 4)]
    public async Task OnlyAnExplicitReviewReleasesTheLatestDraft(string firstReview, int expectedCalls)
    {
        const string question = "Is delivery guaranteed on January 17?";
        const string promise = "Delivery is guaranteed.";
        const string correction = "January 17 is the requested date only.";
        var repository = new AgentTests.Repository();
        var calls = 0;
        using var client = new ScriptedClient((options, messages) =>
        {
            Assert.Empty(options?.Tools ?? []);
            Assert.Contains(messages, m => m.Text.Contains(question) && m.Text.Contains("2026-01-17") && m.Text.Contains("10249"));
            var firstDraft = expectedCalls == 2 ? correction : promise;
            switch (++calls)
            {
                case 1:
                    return new(ChatRole.Assistant, firstDraft);
                case 2:
                    Assert.Contains(messages, m => m.Text == firstDraft);
                    return new(ChatRole.Assistant, firstReview);
                case 3:
                    Assert.Contains(messages, m => m.Text == firstReview);
                    return new(ChatRole.Assistant, correction);
                default:
                    Assert.Contains(messages, m => m.Text == correction);
                    return new(ChatRole.Assistant, "APPROVED");
            }
        });
        var orders = new OrderService(repository);
        var chat = new DeliveryGroupChat(orders, AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation()));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await chat.AskAsync(10249, question, timeout.Token);

        Assert.Equal(expectedCalls, calls);
        Assert.Equal(correction, result?.Answer);
        Assert.Equal(1, repository.Reads);
    }

    [Fact]
    public async Task WriterCannotApproveAndLimitDoesNotReleaseDraft()
    {
        var calls = 0;
        using var client = new ScriptedClient((_, _) =>
            new(ChatRole.Assistant, ++calls % 2 == 1 ? "APPROVED" : "REVISE: Answer the question."));
        var orders = new OrderService(new AgentTests.Repository());
        var chat = new DeliveryGroupChat(orders, AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation()));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await chat.AskAsync(10249, "When will it arrive?", timeout.Token);
        Assert.Equal(4, calls);
        Assert.True(result!.RequiresReview);
        Assert.Null(result.Answer);
    }
}
