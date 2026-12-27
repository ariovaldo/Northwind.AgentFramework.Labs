using System.Text.Json.Serialization;
using Northwind.Application;
using Northwind.Infrastructure;
using Northwind.Infrastructure.Observability;

var builder = WebApplication.CreateBuilder(args);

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
    app.MapOpenApi();

app.MapControllers();
app.Run();

public partial class Program;
