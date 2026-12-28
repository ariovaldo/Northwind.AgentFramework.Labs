# Northwind · Architecture

[English](../README.md) · [Português](../README.pt-BR.md) · [Roteiro](learning-roadmap.md)

## Order lookup at runtime

```mermaid
flowchart TD
    Client[HTTP client] --> API[Northwind.Api]
    API -->|GET order| Service[OrderService]
    API -->|Ask| Agent[Support agent]
    Agent --> Chat[IChatClient]
    Chat --> Ollama[Ollama]
    Chat --> Foundry[Microsoft Foundry]
    Agent --> Tools[OrderTools]
    Tools --> Service
    Service --> Domain[Order]
    Service --> Repo[IOrderRepository]
    Repo --> EF[EF Core]
    EF --> DB[(SQL Server)]
    Agent --> Search[PolicyContext]
    Search --> Embeddings[Ollama embeddings]
    Search --> DB
    API -->|MCP inquiry| MCP[Northwind.McpServer]
    MCP -->|GET order| API
```

The arrows show runtime calls. The [application](../src/Northwind.Application/Orders/OrderService.cs) defines the repository contract. [Infrastructure](../src/Northwind.Infrastructure/DependencyInjection.cs) supplies the database implementation. The [domain](../src/Northwind.Domain/Orders/Order.cs) decides whether an order can be cancelled.

## Three ways to check an order

1. **Direct HTTP** gives a baseline for comparing the model's answer. Start in [OrdersController](../src/Northwind.Api/Controllers/OrdersController.cs).
2. **Agent tools** let the model request an operation. [OrderTools](../src/Northwind.Infrastructure/AI/Tools/OrderTools.cs) delegates to the application. Inspect the tool result separately from the answer.
3. **MCP** uses a second process. [McpOrderInquiry](../src/Northwind.Infrastructure/AI/Agents/McpOrderInquiry.cs) reaches the MCP server, which calls the API's order endpoint. This return path ends in a direct lookup.

## Dados e limites

A consulta SQL fornece o estado do pedido. [PolicyContext](../src/Northwind.Infrastructure/AI/Knowledge/PolicyContext.cs) busca até três trechos de políticas para contextualizar a resposta. Se a busca falhar, ela pode devolver uma lista vazia. Antes de citar uma política, confira o documento de origem.

As conversas ficam em memória. A aprovação humana permite tentar uma operação, mas o domínio ainda verifica o estado do pedido. A API e o servidor MCP são exemplos locais sem autenticação. Use apenas dados fictícios.
