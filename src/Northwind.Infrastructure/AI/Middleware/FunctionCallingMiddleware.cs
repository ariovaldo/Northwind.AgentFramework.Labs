using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Northwind.Infrastructure.AI.Middleware;

// Instruments tool calls requested by the agent.
public sealed class FunctionCallingMiddleware(ILogger<FunctionCallingMiddleware> logger)
{
    // Forwards the call and records diagnostic information.
    public async ValueTask<object?> InvokeAsync(
        AIAgent agent,
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> next,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Function {FunctionName} started", context.Function.Name);
        try
        {
            var result = await next(context, cancellationToken);
            return result;
        }
        finally
        {
            logger.LogInformation("Function {FunctionName} ended", context.Function.Name);
        }
    }
}
