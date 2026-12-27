using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Northwind.McpServer.Clients;

// Verifies order status retrieval from the configured API endpoint.
public class NorthwindApiClientTests
{
    [Fact]
    public async Task ReadsStatusFromConfiguredOrdersEndpoint()
    {
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("NorthwindApi:BaseAddress", "https://northwind.test/")
                .ConfigureServices(services => services.ConfigureHttpClientDefaults(http =>
                    http.ConfigurePrimaryHttpMessageHandler(() => new OrdersHandler()))));

        var client = app.Services.GetRequiredService<NorthwindApiClient>();

        Assert.Equal("Pending", await client.GetOrderStatusAsync(10249));
    }

    private sealed class OrdersHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(new Uri("https://northwind.test/api/orders/10249"), request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { orderId = 10249, status = "Pending", shippedDate = (string?)null })
            });
        }
    }
}
