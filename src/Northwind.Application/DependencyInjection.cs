using Microsoft.Extensions.DependencyInjection;
using Northwind.Application.Orders;

namespace Northwind.Application;

public static class DependencyInjection
{
    // Registers the order use cases with the service container.
    public static IServiceCollection AddApplication(this IServiceCollection services)
        => services.AddScoped<OrderService>();
}
