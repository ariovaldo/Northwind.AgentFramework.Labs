[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 08 · Workflows

## O que precisa ser repetido quando a geração da resposta falha?

O grafo conecta executores por mensagens tipadas. Uma etapa pode encaminhar uma mensagem ou publicar uma saída. O ponto de controle após a consulta permite retomar a redação com os dados já obtidos.

## Retomar o fluxo após uma falha

Compare `ResumesAfterLookupWithoutReadingOrderAgain` com `LookupFailureLeavesNoOrderToResume`. Identifique o estado persistido em cada caso e conte quantas vezes o repositório foi consultado.

### Teste de referência

Abra [CheckpointingWorkflowTests.cs](../../tests/Northwind.Infrastructure.Tests/CheckpointingWorkflowTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 08-workflows
dotnet test Northwind.sln --filter "FullyQualifiedName~CheckpointingWorkflowTests"
```

## Exercício

Abra o teste que reabre o armazenamento em disco. Que informação precisa sobreviver ao processo? Pense também em quando uma leitura antiga deveria ser atualizada.

[← Advanced tools and MCP](07-advanced-tools-mcp.md) · [Multi-agent systems →](09-multi-agent-systems.md)
