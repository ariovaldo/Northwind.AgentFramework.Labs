using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

// Tests the MCP tool contract and handling of API errors.
public class OrderToolTests : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services => services.ConfigureHttpClientDefaults(http =>
            http.ConfigurePrimaryHttpMessageHandler(() => new OrdersHandler())));
    }

    private sealed class OrdersHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(request.RequestUri!.AbsolutePath switch
            {
                "/api/orders/10248" => new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = JsonContent.Create(new { status = "Shipped" }) },
                "/api/orders/10249" => new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = JsonContent.Create(new { status = "Pending" }) },
                "/api/orders/99999" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "/api/orders/50001" => new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    { Content = new StringContent("Private server diagnostic") },
                "/api/orders/50002" => throw new HttpRequestException("Private connection diagnostic"),
                "/api/orders/50003" => throw new TaskCanceledException("Private timeout diagnostic", new TimeoutException()),
                "/api/orders/50004" => new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("{invalid") },
                "/api/orders/50005" => new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = JsonContent.Create(new { status = "Private diagnostic" }) },
                _ => throw new InvalidOperationException("Unexpected order request.")
            });
        }
    }

    [Fact]
    public async Task ListsOnlyGetOrderStatus()
    {
        await using var client = await CreateMcpClientAsync();
        var tool = Assert.Single(await client.ListToolsAsync());

        Assert.Equal("GetOrderStatus", tool.Name);
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
    }

    [Fact]
    public async Task RequiresIntegerOrderId()
    {
        await using var client = await CreateMcpClientAsync();
        var schema = Assert.Single(await client.ListToolsAsync()).ProtocolTool.InputSchema;

        var properties = schema.GetProperty("properties");
        Assert.Single(properties.EnumerateObject());
        var orderId = properties.GetProperty("orderId");
        Assert.Equal("integer", orderId.GetProperty("type").GetString());
        Assert.Equal("orderId", Assert.Single(schema.GetProperty("required").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData(10248, "Shipped")]
    [InlineData(10249, "Pending")]
    [InlineData(99999, "Order not found")]
    public async Task ReturnsBusinessResult(int orderId, string expected)
    {
        await using var client = await CreateMcpClientAsync();
        var result = await client.CallToolAsync("GetOrderStatus",
            new Dictionary<string, object?> { ["orderId"] = orderId });

        Assert.False(result.IsError is true);
        Assert.Equal(expected, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Theory]
    [InlineData(50001, "The order service is unavailable.")]
    [InlineData(50002, "The order service is unavailable.")]
    [InlineData(50003, "The order status request timed out.")]
    [InlineData(50004, "The order service returned an invalid response.")]
    [InlineData(50005, "The order service returned an invalid response.")]
    public async Task ReturnsSafeToolErrorForApiFailure(int orderId, string expected)
    {
        await using var client = await CreateMcpClientAsync();
        var result = await client.CallToolAsync("GetOrderStatus",
            new Dictionary<string, object?> { ["orderId"] = orderId });

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.EndsWith(expected, text);
        Assert.DoesNotContain("Private", text);
    }

    [Fact]
    public async Task RejectsUnknownTool()
    {
        await using var client = await CreateMcpClientAsync();
        var error = await Assert.ThrowsAsync<McpProtocolException>(
            () => client.CallToolAsync("UnknownTool").AsTask());

        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
    }

    [Fact]
    public async Task RejectsMissingOrderId()
    {
        await using var client = await CreateMcpClientAsync();
        var result = await client.CallToolAsync("GetOrderStatus", new Dictionary<string, object?>());

        Assert.True(result.IsError);
    }

    private Task<McpClient> CreateMcpClientAsync()
    {
        var http = CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, http, ownsHttpClient: true);

        return McpClient.CreateAsync(transport);
    }
}
