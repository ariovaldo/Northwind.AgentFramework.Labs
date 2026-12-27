using System.Net;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Northwind.Application.Orders;
using Northwind.Infrastructure.AI.Tools;

// Lesson 10.5 - Only the drafting step can switch to the fallback provider.
public class DeliveryFallbackTests
{
    private readonly AgentTests.Repository _repository = new();

    private async Task<string?> AnswerAsync(int orderId, IChatClient primary, IChatClient? fallback,
        CancellationToken token = default)
    {
        var orders = new OrderService(_repository);
        var date = await orders.GetRequestedDeliveryDateAsync(orderId, token);
        if (date is null)
            return null;

        var facts = JsonSerializer.Serialize(new { OrderId = orderId, RequestedDeliveryDate = DateOnly.FromDateTime(date.Value) });
        async Task<string> WriteAsync(IChatClient client)
        {
            var factory = AgentTests.CreateFactory(client, new OrderTools(orders), AgentTests.Conversation());
            return (await factory.CreateDeliveryWriter().RunAsync(facts, cancellationToken: token)).Text;
        }

        try
        {
            return await WriteAsync(primary);
        }
        catch (Exception ex) when (fallback is not null && !token.IsCancellationRequested && ex is
            HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } or
            HttpRequestException { StatusCode: HttpStatusCode.ServiceUnavailable } or
            OperationCanceledException { InnerException: TimeoutException } or TimeoutException)
        {
            return await WriteAsync(fallback);
        }
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("503")]
    [InlineData("timeout")]
    public async Task ReusesFactsOnceForTransientFailures(string failure)
    {
        var attempts = new List<string>();
        using var primary = new ScriptedClient((_, messages) =>
        {
            attempts.Add(messages.Last().Text);
            throw failure switch
            {
                "connection" => new HttpRequestException(HttpRequestError.ConnectionError),
                "503" => new HttpRequestException("Unavailable", null, HttpStatusCode.ServiceUnavailable),
                _ => new TaskCanceledException("Timeout", new TimeoutException())
            };
        });
        using var fallback = new ScriptedClient((options, messages) =>
        {
            Assert.Empty(options!.Tools ?? []);
            attempts.Add(messages.Last().Text);
            return new(ChatRole.Assistant, "2026-01-17, not guaranteed.");
        });

        Assert.Equal("2026-01-17, not guaranteed.", await AnswerAsync(10249, primary, fallback));
        Assert.Equal(2, attempts.Count);
        Assert.Contains("2026-01-17", attempts[0]);
        Assert.Equal(attempts[0], attempts[1]);
        Assert.Equal(1, _repository.Reads);
    }

    [Fact]
    public async Task DoesNotSwitchForBusinessResultsOrUnverifiedText()
    {
        using var primary = new ScriptedClient((_, _) => new(ChatRole.Assistant, "I'll check."));
        using var fallback = new ScriptedClient((_, _) => throw new InvalidOperationException());
        Assert.Null(await AnswerAsync(999999, fallback, fallback));
        Assert.Equal("I'll check.", await AnswerAsync(10249, primary, fallback));
    }

    [Fact]
    public async Task PreservesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var primary = new ScriptedClient((_, _) =>
        {
            cancellation.Cancel();
            throw new TaskCanceledException("Cancelled", new TimeoutException(), cancellation.Token);
        });
        using var fallback = new ScriptedClient((_, _) => throw new InvalidOperationException());
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AnswerAsync(10249, primary, fallback, cancellation.Token));
        Assert.IsType<TimeoutException>(error.InnerException);
    }

    [Fact]
    public async Task StopsWhenFallbackIsDisabledOrAlsoFails()
    {
        using var primary = new ScriptedClient((_, _) => throw new TimeoutException());
        using var fallback = new ScriptedClient((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError));
        await Assert.ThrowsAsync<TimeoutException>(() => AnswerAsync(10249, primary, null));
        await Assert.ThrowsAsync<HttpRequestException>(() => AnswerAsync(10249, primary, fallback));
    }
}
