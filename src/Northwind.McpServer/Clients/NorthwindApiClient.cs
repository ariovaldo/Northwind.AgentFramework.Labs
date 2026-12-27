using System.Net;

namespace Northwind.McpServer.Clients;

// Queries the orders API on behalf of the MCP server.
public sealed class NorthwindApiClient(HttpClient http)
{
    // Gets the order status or returns null for a missing order.
    public async Task<string?> GetOrderStatusAsync(int orderId, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"api/orders/{orderId}", cancellationToken);
        // Only HTTP 404 means the order is missing. Other failures must reach the tool.
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        var order = await response.Content.ReadFromJsonAsync<OrderResponse>(cancellationToken);
        if (order?.Status is not ("Pending" or "Shipped" or "Cancelled"))
            throw new InvalidDataException("The Northwind API returned an invalid order status.");

        return order.Status;
    }

    // Contains the HTTP response fields needed by the tool.
    private sealed record OrderResponse(string Status);
}
