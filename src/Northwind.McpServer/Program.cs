using Northwind.McpServer.Clients;
using Northwind.McpServer.Tools;

var builder = WebApplication.CreateBuilder(args);

// The MCP server queries the API so the order service retains responsibility for business rules.
builder.Services.AddHttpClient<NorthwindApiClient>(client =>
{
    var address = builder.Configuration["NorthwindApi:BaseAddress"];
    if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        throw new InvalidOperationException("Set NorthwindApi:BaseAddress to an absolute HTTP or HTTPS URL.");

    client.BaseAddress = uri;
});

builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<OrderTools>();

var app = builder.Build();

app.MapMcp("/mcp");

app.Run();

// Exposes the application entry point to integration tests.
public partial class Program;
