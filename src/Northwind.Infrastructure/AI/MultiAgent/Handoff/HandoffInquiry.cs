using System.Collections.Concurrent;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Northwind.Application.AI.Agents;
using Northwind.Infrastructure.AI.Agents;

namespace Northwind.Infrastructure.AI.MultiAgent.Handoff;

// Lesson 09.2 - The tool scope follows the conversation across HTTP requests.
internal sealed class HandoffInquiry(IServiceScopeFactory scopes, ILogger<HandoffInquiry> logger)
    : ISupportInquiry, IAsyncDisposable
{
    private readonly ConcurrentDictionary<Guid, Conversation> _sessions = new();
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);

    // Keeps the specialist's workflow run and service scope alive between turns.
    private sealed class Conversation(AsyncServiceScope scope)
    {
        public AsyncServiceScope Scope { get; } = scope;
        public StreamingRun? Run { get; set; }
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public CancellationTokenSource Idle { get; } = new(IdleTimeout);
        public Task Cleanup { get; set; } = Task.CompletedTask;
    }

    // Starts or continues a conversation and returns null for an unknown session.
    public async Task<SupportReply?> AskAsync(string message, Guid? sessionId = null, CancellationToken cancellationToken = default)
    {
        var id = sessionId ?? Guid.NewGuid();
        if (sessionId is null)
        {
            var created = new Conversation(scopes.CreateAsyncScope());
            created.Cleanup = ExpireAsync(id, created);
            _sessions[id] = created;
        }

        if (!_sessions.TryGetValue(id, out var session))
            return null;

        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            if (!_sessions.ContainsKey(id) || session.Idle.IsCancellationRequested)
                return null;
            session.Idle.CancelAfter(Timeout.InfiniteTimeSpan);
            var factory = session.Scope.ServiceProvider.GetRequiredService<SupportAgentFactory>();
            session.Run ??= await InProcessExecution.OpenStreamingAsync(SupportHandoff.Build(factory));
            var answer = await SupportHandoff.AskAsync(session.Run, message, cancellationToken);
            session.Idle.CancelAfter(IdleTimeout);
            return new(id, answer);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            session.Idle.Cancel();
            logger.LogWarning("Handoff failed with {ErrorType}.", ex.GetBaseException().GetType().Name);
            if (ex.GetBaseException() is OperationCanceledException or TimeoutException || ex is OperationCanceledException)
                throw new OperationCanceledException("Handoff timed out.", ex);
            throw new HttpRequestException("Handoff unavailable.", ex);
        }
        catch
        {
            session.Idle.Cancel();
            throw;
        }
        finally
        {
            session.Gate.Release();
        }
    }

    // Releases conversation resources after the idle timeout.
    private async Task ExpireAsync(Guid id, Conversation session)
    {
        await Task.Delay(Timeout.Infinite, session.Idle.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await session.Gate.WaitAsync();
        try
        {
            _sessions.TryRemove(id, out _);
            await using var scope = session.Scope;
            if (session.Run is not null)
                await session.Run.DisposeAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to close handoff conversation.");
        }
        finally
        {
            session.Idle.Dispose();
            session.Gate.Release();
        }
    }

    // Ends conversations and disposes their service scopes.
    public async ValueTask DisposeAsync()
    {
        foreach (var (id, session) in _sessions)
        {
            await session.Gate.WaitAsync();
            try
            {
                if (_sessions.ContainsKey(id))
                    session.Idle.Cancel();
            }
            finally
            {
                session.Gate.Release();
            }
            await session.Cleanup;
        }
    }
}
