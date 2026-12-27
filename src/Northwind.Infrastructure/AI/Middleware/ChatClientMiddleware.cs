using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Northwind.Infrastructure.AI.Middleware;

// Records telemetry for model calls.
public sealed class ChatClientMiddleware(ILogger<ChatClientMiddleware> logger)
{
    // Forwards the call and records diagnostic information.
    public async Task InvokeAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        Func<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken, Task> next,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Chat client call started");
        try
        {
            await next(messages, options, cancellationToken);
        }
        finally
        {
            logger.LogInformation("Chat client call ended");
        }
    }
}
