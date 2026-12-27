using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Northwind.Api.Contracts.Support;
using Northwind.Application.AI.Agents;
using Northwind.Application.AI.Workflows;

namespace Northwind.Api.Controllers;

[ApiController]
[Route("api/support")]
public sealed class SupportController : ControllerBase
{
    [HttpPost("ollama/workflows/cancellation")]
    public Task<ActionResult<CancellationInquiryResponse>> CancellationOllama(
        [FromServices] ICancellationInquiry inquiry, [FromBody] CancellationInquiryRequest request,
        CancellationToken cancellationToken) => CancellationAsync(inquiry, request, cancellationToken);

    [HttpPost("foundry/workflows/cancellation")]
    public Task<ActionResult<CancellationInquiryResponse>> CancellationFoundry(
        [FromKeyedServices("Foundry")] ICancellationInquiry inquiry, [FromBody] CancellationInquiryRequest request,
        CancellationToken cancellationToken) => CancellationAsync(inquiry, request, cancellationToken);

    [HttpPost("foundry/workflows/multi-agent/cancellation")]
    public Task<ActionResult<CancellationInquiryResponse>> MultiAgentCancellationFoundry(
        [FromKeyedServices("MultiAgentFoundry")] ICancellationInquiry inquiry, [FromBody] CancellationInquiryRequest request,
        CancellationToken cancellationToken) => CancellationAsync(inquiry, request, cancellationToken);

    private async Task<ActionResult<CancellationInquiryResponse>> CancellationAsync(
        ICancellationInquiry inquiry, CancellationInquiryRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var answer = await inquiry.AskAsync(request.OrderId, cancellationToken);
            return Ok(new CancellationInquiryResponse(request.OrderId, answer));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is OperationCanceledException or TimeoutException)
        {
            return Problem(statusCode: 504, title: "The cancellation inquiry timed out.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 503, title: "The cancellation inquiry is unavailable.");
        }
    }

    [HttpPost("ollama/approvals")]
    public Task<IActionResult> DecideOllama([FromServices] ICustomerSupportAgent agent,
        [FromBody] ApprovalRequest request, CancellationToken cancellationToken)
        => DecideAsync(agent, request, cancellationToken);

    [HttpPost("foundry/approvals")]
    public Task<IActionResult> DecideFoundry([FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] ApprovalRequest request, CancellationToken cancellationToken)
        => DecideAsync(agent, request, cancellationToken);

    private ObjectResult ApprovalProblem(ApprovalException exception) => exception.Error switch
    {
        ApprovalError.Expired => Problem(statusCode: 410, title: "Approval expired."),
        ApprovalError.Unknown => Problem(statusCode: 404, title: "Approval not found."),
        ApprovalError.Pending => Problem(statusCode: 409, title: "Resolve pending approvals first."),
        ApprovalError.Duplicate => Problem(statusCode: 409, title: "Duplicate approval decision."),
        _ => Problem(statusCode: 400, title: "Provide one decision per pending approval.")
    };

    private static AskSupportResponse ToResponse(SupportReply reply)
        => new(reply.SessionId, reply.Approvals is null ? reply.Answer : null, reply.Approvals);

    private async Task<IActionResult> DecideAsync(ICustomerSupportAgent agent, ApprovalRequest request,
        CancellationToken cancellationToken)
    {
        if (request.SessionId == Guid.Empty || request.Decisions.Any(d => d is null || d.ApprovalId == Guid.Empty))
            return Problem(statusCode: 400, title: "Session and approval identifiers are required.");

        try
        {
            var decisions = request.Decisions.Select(d => new ApprovalDecision(d.ApprovalId, d.Approved, d.Reason)).ToArray();
            var reply = await agent.DecideAsync(request.SessionId, decisions, cancellationToken);
            if (reply is null)
                return Problem(statusCode: 404, title: "Support session not found or expired.");
            return reply.Result is null ? Ok(ToResponse(reply)) : Ok(new StructuredSupportReply(reply.SessionId, reply.Result));
        }
        catch (ApprovalException ex)
        {
            return ApprovalProblem(ex);
        }
        catch (JsonException)
        {
            return Problem(statusCode: 502, title: "Invalid structured response.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 504, title: "The support model timed out.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 503, title: "The support server or model is unavailable.");
        }
    }

    [HttpPost("ollama/ask")]
    public Task<ActionResult<AskSupportResponse>> AskOllama(
        [FromServices] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    [HttpPost("mcp/ollama/ask")]
    public Task<ActionResult<AskSupportResponse>> AskMcpOllama(
        [FromKeyedServices("Mcp")] ISupportInquiry agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    [HttpPost("mcp/foundry/ask")]
    public Task<ActionResult<AskSupportResponse>> AskMcpFoundry(
        [FromKeyedServices("McpFoundry")] ISupportInquiry agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    [HttpPost("foundry/ask")]
    public Task<ActionResult<AskSupportResponse>> AskFoundry(
        [FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    private async Task<ActionResult<AskSupportResponse>> AskAsync(
        ISupportInquiry agent,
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

            return Ok(ToResponse(reply));
        }
        catch (ApprovalException ex)
        {
            return ApprovalProblem(ex);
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

    [HttpPost("ollama/stream")]
    public Task<IActionResult> StreamOllama(
        [FromServices] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => StreamAsync(agent, request, cancellationToken);

    [HttpPost("foundry/stream")]
    public Task<IActionResult> StreamFoundry(
        [FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => StreamAsync(agent, request, cancellationToken);

    [HttpPost("ollama/structured")]
    public Task<ActionResult<StructuredSupportReply>> StructuredOllama(
        [FromServices] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => StructuredAsync(agent, request, cancellationToken);

    [HttpPost("ollama/structured/stream")]
    public Task<IActionResult> StreamStructuredOllama(
        [FromServices] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => StreamAsync(agent, request, cancellationToken, structured: true);

    [HttpPost("foundry/structured")]
    public Task<ActionResult<StructuredSupportReply>> StructuredFoundry(
        [FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => StructuredAsync(agent, request, cancellationToken);

    [HttpPost("foundry/structured/stream")]
    public Task<IActionResult> StreamStructuredFoundry(
        [FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => StreamAsync(agent, request, cancellationToken, structured: true);

    private async Task<ActionResult<StructuredSupportReply>> StructuredAsync(
        ICustomerSupportAgent agent, AskSupportRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await agent.AskStructuredAsync(request.Message, request.SessionId, cancellationToken);
            return reply is null
                ? Problem(statusCode: 404, title: "Support session not found or expired.")
                : Ok(reply);
        }
        catch (ApprovalException ex)
        {
            return ApprovalProblem(ex);
        }
        catch (JsonException)
        {
            return Problem(statusCode: 502, title: "Invalid structured response.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 504, title: "The support model timed out.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 503, title: "The support server or model is unavailable.");
        }
    }

    private async Task<IActionResult> StreamAsync(
        ICustomerSupportAgent agent, AskSupportRequest request, CancellationToken cancellationToken, bool structured = false)
    {
        async Task WriteLineAsync(object item)
        {
            await Response.WriteAsync(JsonSerializer.Serialize(item, JsonSerializerOptions.Web) + "\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        try
        {
            Guid? sessionId = null;
            Response.ContentType = "application/x-ndjson";
            CustomerSupportResponse? answer = null;
            var stream = structured
                ? agent.StreamStructuredAsync(request.Message, request.SessionId, cancellationToken)
                : agent.StreamAsync(request.Message, request.SessionId, cancellationToken);
            await foreach (var part in stream)
            {
                sessionId = part.SessionId;
                if (part.Approvals is not null)
                {
                    await WriteLineAsync(new { type = "approval_required", sessionId, approvals = part.Approvals });
                    return new EmptyResult();
                }
                answer = part.Result;
                if (part.Answer.Length > 0)
                {
                    await WriteLineAsync(new { type = "delta", text = part.Answer });
                }
            }

            if (sessionId is null)
            {
                Response.ContentType = null;
                return Problem(statusCode: 404, title: "Support session not found or expired.");
            }

            await WriteLineAsync(structured
                ? new { type = "done", sessionId, answer }
                : new { type = "done", sessionId });
        }
        catch (ApprovalException ex) when (!Response.HasStarted)
        {
            Response.ContentType = null;
            return ApprovalProblem(ex);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // The caller disconnected. There is no response to finish.
        }
        catch (Exception ex)
        {
            var invalid = structured && ex is JsonException;
            var timeout = ex is OperationCanceledException or TimeoutException;
            if (!Response.HasStarted)
            {
                Response.ContentType = null;
                return Problem(statusCode: invalid ? 502 : timeout ? 504 : 503,
                    title: invalid ? "Invalid structured response." : timeout ? "The support model timed out." : "Support streaming failed.");
            }

            try
            {
                await WriteLineAsync(new { type = "error", code = invalid ? "invalid_response" : timeout ? "timeout" : "stream_failed" });
            }
            catch (Exception writeError) when (writeError is IOException or OperationCanceledException)
            {
                HttpContext.Abort();
            }
        }

        return new EmptyResult();
    }
}
