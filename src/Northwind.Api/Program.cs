using System.Text.Json.Serialization;
using Northwind.Application;
using Northwind.Infrastructure;
using Northwind.Infrastructure.Observability;

var builder = WebApplication.CreateBuilder(args);

// The MCP client expects order status names in the JSON response.
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddObservability(builder.Configuration);

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    if (app.Configuration.GetValue("Database:ApplyMigrations", true))
        await app.Services.ApplyMigrationsAsync();

    app.MapOpenApi();
}

app.MapControllers();
app.Run();

// Exposes the application entry point to integration tests.
public partial class Program;
