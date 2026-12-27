using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Agents.AI;

// Exercises investigation, review and handoff workflows with remote models.
public class RemoteModelTests
{
    private sealed class OfflineHandler(string failure) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Assert.Equal("test-model", json.GetProperty("model").GetString());
            return failure switch
            {
                "offline" => throw new HttpRequestException("private diagnostic"),
                "timeout" => throw new TaskCanceledException("private diagnostic"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
                {
                    Content = JsonContent.Create(new { error = "private diagnostic" })
                }
            };
        }
    }

    [Theory]
    [InlineData("offline", HttpStatusCode.ServiceUnavailable)]
    [InlineData("timeout", HttpStatusCode.GatewayTimeout)]
    [InlineData("missing-model", HttpStatusCode.ServiceUnavailable)]
    public async Task MapsProviderFailuresWithoutRetry(string failure, HttpStatusCode expected)
    {
        var handler = new OfflineHandler(failure);
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:ApplyMigrations", "false");
            builder.UseSetting("ConnectionStrings:Northwind", "Server=localhost;Database=Northwind");
            builder.UseSetting("AI:Ollama:ModelName", "test-model");
            builder.ConfigureServices(services => services.AddScoped(_ =>
                new TextSearchProvider((_, _) =>
                    Task.FromResult<IEnumerable<TextSearchProvider.TextSearchResult>>([]))));
            builder.ConfigureServices(services => services.AddSingleton(_ =>
                new HttpClient(handler) { BaseAddress = new Uri("http://test.invalid") }));
        });
        using var client = app.CreateClient();
        var result = await client.PostAsJsonAsync("/api/support/ollama/ask", new { message = "Order 10248?" });
        Assert.Equal(expected, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("private diagnostic", await result.Content.ReadAsStringAsync());
        Assert.Equal(1, handler.Calls);
    }
}
