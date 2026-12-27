using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Northwind.Api.Contracts.Support;
using Northwind.Application.AI.Agents;
using Northwind.Application.AI.Workflows;

namespace Northwind.Api.Controllers;

// Routes support requests to the selected workflow and provider.
[ApiController]
[Route("api/support")]
public sealed class SupportController : ControllerBase
{
    // Starts an investigation into a customer's order question.
    [HttpPost("ollama/multi-agent/magentic")]
    public async Task<ActionResult<InvestigationResult>> InvestigateOrder(
        [FromServices] IOrderInvestigation investigation, [FromBody] DeliveryReviewRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await investigation.AskAsync(request.OrderId, request.Question, cancellationToken);
            return result is null ? NotFound() : Ok(result);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex.GetBaseException() is OperationCanceledException or TimeoutException)
        {
            return Problem(statusCode: 504, title: "The order investigation timed out.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 503, title: "The order investigation is unavailable.");
        }
    }

    // Requests a delivery answer that requires reviewer approval.
    [HttpPost("ollama/multi-agent/group-chat")]
    public async Task<ActionResult<DeliveryReview>> ReviewDelivery(
        [FromServices] IDeliveryReview review, [FromBody] DeliveryReviewRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await review.AskAsync(request.OrderId, request.Question, cancellationToken);
            return result is null ? NotFound() : Ok(result);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex.GetBaseException() is OperationCanceledException or TimeoutException)
        {
            return Problem(statusCode: 504, title: "The delivery review timed out.");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Problem(statusCode: 503, title: "The delivery review is unavailable.");
        }
    }

    // Continues the Ollama conversation with the specialist selected by triage.
    [HttpPost("ollama/multi-agent/handoff")]
    public Task<ActionResult<AskSupportResponse>> HandoffOllama(
        [FromKeyedServices("HandoffOllama")] ISupportInquiry agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    // Checks cancellation eligibility through Ollama.
    [HttpPost("ollama/workflows/cancellation")]
    public Task<ActionResult<CancellationInquiryResponse>> CancellationOllama(
        [FromServices] ICancellationInquiry inquiry, [FromBody] CancellationInquiryRequest request,
        CancellationToken cancellationToken) => CancellationAsync(inquiry, request, cancellationToken);

    // Checks cancellation eligibility through Foundry.
    [HttpPost("foundry/workflows/cancellation")]
    public Task<ActionResult<CancellationInquiryResponse>> CancellationFoundry(
        [FromKeyedServices("Foundry")] ICancellationInquiry inquiry, [FromBody] CancellationInquiryRequest request,
        CancellationToken cancellationToken) => CancellationAsync(inquiry, request, cancellationToken);

    // Combines order and policy analyses to explain cancellation options through Foundry.
    [HttpPost("foundry/workflows/multi-agent/cancellation")]
    public Task<ActionResult<CancellationInquiryResponse>> MultiAgentCancellationFoundry(
        [FromKeyedServices("MultiAgentFoundry")] ICancellationInquiry inquiry, [FromBody] CancellationInquiryRequest request,
        CancellationToken cancellationToken) => CancellationAsync(inquiry, request, cancellationToken);

    // Runs the cancellation inquiry and pairs the answer with the order ID.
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

    // Applies the user's decisions to pending calls in the Ollama session.
    [HttpPost("ollama/approvals")]
    public Task<IActionResult> DecideOllama([FromServices] ICustomerSupportAgent agent,
        [FromBody] ApprovalRequest request, CancellationToken cancellationToken)
        => DecideAsync(agent, request, cancellationToken);

    // Applies the user's decisions to pending calls in the Foundry session.
    [HttpPost("foundry/approvals")]
    public Task<IActionResult> DecideFoundry([FromKeyedServices("Foundry")] ICustomerSupportAgent agent,
        [FromBody] ApprovalRequest request, CancellationToken cancellationToken)
        => DecideAsync(agent, request, cancellationToken);

    // Maps an approval error to an HTTP problem response.
    private ObjectResult ApprovalProblem(ApprovalException exception) => exception.Error switch
    {
        ApprovalError.Expired => Problem(statusCode: 410, title: "Approval expired."),
        ApprovalError.Unknown => Problem(statusCode: 404, title: "Approval not found."),
        ApprovalError.Pending => Problem(statusCode: 409, title: "Resolve pending approvals first."),
        ApprovalError.Duplicate => Problem(statusCode: 409, title: "Duplicate approval decision."),
        _ => Problem(statusCode: 400, title: "Provide one decision per pending approval.")
    };

    // Maps an agent reply to the support API response.
    private static AskSupportResponse ToResponse(SupportReply reply)
        => new(reply.SessionId, reply.Approvals is null ? reply.Answer : null, reply.Approvals);

    // Resumes the session with decisions for pending tool calls.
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

    // Uses Ollama to look up orders through MCP.
    [HttpPost("mcp/ollama/ask")]
    public Task<ActionResult<AskSupportResponse>> AskMcpOllama(
        [FromKeyedServices("Mcp")] ISupportInquiry agent,
        [FromBody] AskSupportRequest request,
        CancellationToken cancellationToken) => AskAsync(agent, request, cancellationToken);

    // Uses Foundry to look up orders through MCP.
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

    // Forwards the message to the selected service and handles unknown sessions.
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

    // Requests a typed reply and maps service failures to HTTP responses.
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

    // Streams assistant text and returns session information at the end of the turn.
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
