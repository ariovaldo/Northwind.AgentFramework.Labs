using Microsoft.AspNetCore.Mvc;
using Northwind.Api.Contracts.Support;
using Northwind.Application.AI.Agents;

namespace Northwind.Api.Controllers;

[ApiController]
[Route("api/support")]
public sealed class SupportController : ControllerBase
{
    [HttpPost("ollama/ask")]
    public Task<ActionResult<AskSupportResponse>> AskOllama(
        [FromServices] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    [HttpPost("foundry/ask")]
    public Task<ActionResult<AskSupportResponse>> AskFoundry(
        [FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    private async Task<ActionResult<AskSupportResponse>> AskAsync(
        ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var reply = await agent.AskAsync(request.Message, request.SessionId, cancellationToken);
            if (reply is null)
            {
                return Problem(statusCode: 404, title: "Support session not found or expired.");
            }

            return Ok(new AskSupportResponse(reply.SessionId, reply.Answer));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 504, title: "The support model timed out.");
        }
        catch (HttpRequestException)
        {
            return Problem(statusCode: 503, title: "The support server or model is unavailable.");
        }
    }
}
