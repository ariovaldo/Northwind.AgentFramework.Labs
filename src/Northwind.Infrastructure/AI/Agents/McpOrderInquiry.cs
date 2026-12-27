using System.ClientModel;
using Azure.Identity;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using Northwind.Application.AI.Agents;
using OllamaSharp.Models.Exceptions;

namespace Northwind.Infrastructure.AI.Agents;

// Makes the order status tool discovered through MCP available to the agent.
internal sealed class McpOrderInquiry(
    HttpClient http,
    SupportAgentFactory factory,
    SupportAgentSessions sessions,
    string agentName) : ISupportInquiry
{
    // Starts or continues a conversation and returns null for an unknown session.
    public async Task<SupportReply?> AskAsync(string message, Guid? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = http.BaseAddress!,
            TransportMode = HttpTransportMode.StreamableHttp
        }, http, ownsHttpClient: false);

        try
        {
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
            var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
            var status = tools.FirstOrDefault(tool => tool.Name == "GetOrderStatus");
            if (status is null)
                throw new HttpRequestException("The MCP order status tool is unavailable.");

            var agent = factory.CreateMcpAgent(agentName, status);
            return await sessions.RunAsync(agent, message, sessionId, cancellationToken);
        }
        catch (Exception ex) when (ex is McpException or OllamaException or ModelDoesNotSupportToolsException
            or ClientResultException or AuthenticationFailedException)
        {
            throw new HttpRequestException("The MCP server or model is unavailable.", ex);
        }
    }
}
