[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 06 · Embeddings and RAG

## Como buscar uma política sem depender das palavras exatas?

A ingestão divide o Markdown em trechos e salva origem, posição, conteúdo e vetor em `knowledge.DocumentChunks`. O modelo `qwen3-embedding:0.6b` produz vetores de 1.024 dimensões neste laboratório. A pergunta deve usar o mesmo espaço vetorial.

## Recuperar trechos de políticas

Depois de indexar os documentos, execute `dotnet run --file tools/SqlPolicies.cs -- --search "Quanto tempo demora meu reembolso?"`. Leia os trechos e confira a fonte em `Knowledge/Policies`. A similaridade de cosseno ordena resultados e não representa probabilidade.

### Teste de referência

Abra [PolicyIngestionTests.cs](../../tests/Northwind.Infrastructure.Tests/PolicyIngestionTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 06-embeddings-rag
dotnet test Northwind.sln --filter "FullyQualifiedName~PolicyIngestionTests"
```

## Exercício

Reformule a pergunta sem alterar o sentido. Compare as três primeiras posições. Qual trecho sustenta a resposta? Ao remover um arquivo, verifique se sobraram registros antigos no banco.

[← Human in the loop](05-human-in-the-loop.md) · [Advanced tools and MCP →](07-advanced-tools-mcp.md)
