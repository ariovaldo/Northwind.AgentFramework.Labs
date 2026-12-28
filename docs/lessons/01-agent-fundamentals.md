[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 01 · Agent fundamentals

## Como o agente descobre se o pedido 10248 foi enviado?

O modelo escolhe uma função com base no nome, nos parâmetros e na descrição. O framework executa a função em C# e devolve o resultado ao modelo. Uma única execução do agente pode exigir duas chamadas ao modelo, uma para solicitar a consulta e outra para redigir a resposta.

## Consultar um pedido com uma ferramenta

Acompanhe `OrderTools` até `OrderService`. Compare a resposta do agente com `GET /api/orders/10248`. O estado esperado é `Shipped`. A data de entrega solicitada é 16 de janeiro de 2026. Não a confunda com a data de envio.

### Teste de referência

Abra [AgentTests.cs](../../tests/Northwind.Infrastructure.Tests/AgentTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 01-agent-fundamentals
dotnet test Northwind.sln --filter "FullyQualifiedName~AgentTests"
```

## Exercício

O que acontece se a ferramenta não encontrar o pedido? Identifique onde o código representa a ausência de dados.

[Agent sessions →](02-agent-sessions.md)
