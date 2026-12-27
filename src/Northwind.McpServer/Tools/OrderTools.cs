using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Northwind.McpServer.Clients;

namespace Northwind.McpServer.Tools;

// Exposes the API's order status lookup as a read-only MCP tool.
[McpServerToolType]
public sealed class OrderTools(NorthwindApiClient orders)
{
    // Reports the order status or indicates that the order was not found.
    [McpServerTool(Name = "GetOrderStatus", ReadOnly = true)]
    [Description("Returns the order status or Order not found. Shipment does not confirm delivery.")]
    public async Task<string> GetOrderStatusAsync(
        [Description("The customer-provided numeric order ID.")] int orderId,
        CancellationToken cancellationToken)
    {
        try
        {
            return await orders.GetOrderStatusAsync(orderId, cancellationToken) ?? "Order not found";
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new McpException("The order status request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new McpException("The order service is unavailable.", ex);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new McpException("The order service returned an invalid response.", ex);
        }
    }
}
