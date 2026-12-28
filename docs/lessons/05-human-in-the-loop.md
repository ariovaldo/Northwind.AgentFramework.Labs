[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 05 · Human in the loop

## A aprovação garante o cancelamento?

`ApprovalRequiredAIFunction` suspende a execução antes da alteração. A decisão retorna ao mesmo provedor e à mesma sessão com o identificador da aprovação. Mesmo com autorização, `Order.TryCancel` verifica se o pedido continua pendente.

## Aprovar ou recusar um cancelamento

No teste, siga primeiro uma recusa. Confira se a ferramenta foi executada. Depois siga uma aprovação e identifique onde a regra de domínio decide o resultado.

### Teste de referência

Abra [FunctionApprovalTests.cs](../../tests/Northwind.Infrastructure.Tests/FunctionApprovalTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 05-human-in-the-loop
dotnet test Northwind.sln --filter "FullyQualifiedName~FunctionApprovalTests"
```

## Exercício

Compare 10248, já enviado, com 10249, inicialmente pendente. Use dados descartáveis. Explique por que uma aprovação não substitui autenticação nem a verificação de quem é dono do pedido.

[← Middleware and observability](04-middleware-observability.md) · [Embeddings and RAG →](06-embeddings-rag.md)
