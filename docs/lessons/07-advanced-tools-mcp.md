[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 07 · Advanced tools and MCP

## Onde a consulta acontece quando a ferramenta usa MCP?

O cliente MCP chama o servidor separado, que consulta a API via HTTP. O serviço de aplicação continua responsável pelas regras. No fluxo de chamadas do modelo, o `CallId` associa cada solicitação ao resultado correspondente.

## Seguir uma chamada de ferramenta via HTTP

Inicie a API e o servidor MCP em terminais separados. Compare a consulta direta do pedido com a ferramenta MCP. Siga `NorthwindApiClient` até a rota de leitura e observe a tradução de erros.

### Teste de referência

Abra [OrderToolTests.cs](../../tests/Northwind.McpServer.Tests/OrderToolTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 07-advanced-tools-mcp
dotnet test Northwind.sln --filter "FullyQualifiedName~OrderToolTests"
```

## Exercício

Diferencie duas situações nos testes, pedido inexistente e API indisponível. Explique por que permitir várias chamadas em uma resposta não garante que o framework as execute simultaneamente.

[← Embeddings and RAG](06-embeddings-rag.md) · [Workflows →](08-workflows.md)
