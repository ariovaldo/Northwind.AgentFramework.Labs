using Microsoft.AspNetCore.Mvc;
using Northwind.Application.Orders;

namespace Northwind.Api.Controllers;

// Provides direct access to order details through the API.
[ApiController]
[Route("api/orders")]
public sealed class OrdersController(OrderService orders) : ControllerBase
{
    // Looks up the order identified by the route.
    [HttpGet("{orderId:int}")]
    public async Task<ActionResult<OrderDetailsDto>> Get(int orderId, CancellationToken cancellationToken)
    {
        var order = await orders.GetOrderDetailsAsync(orderId, cancellationToken);
        return order is null ? NotFound() : Ok(order);
    }
}
