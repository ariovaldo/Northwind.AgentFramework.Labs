[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 04 · Middleware and observability

## Quantas operações uma pergunta pode gerar?

O middleware do agente acompanha a execução inteira. O do cliente acompanha cada chamada ao modelo. O de função envolve a ferramenta. Com duas chamadas ao modelo e uma consulta, são quatro operações e oito registros se cada operação registrar início e fim.

## Rastrear chamadas entre camadas

Leia os três componentes em `src/Northwind.Infrastructure/AI/Middleware`. Localize onde o controle passa à próxima etapa e onde o encerramento é registrado após uma exceção.

### Teste de referência

Abra [ObservabilityTests.cs](../../tests/Northwind.Infrastructure.Tests/ObservabilityTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 04-middleware-observability
dotnet test Northwind.sln --filter "FullyQualifiedName~ObservabilityTests"
```

## Exercício

Desenhe a sequência com um TraceId e spans distintos. Compare esse identificador com o SessionId, que pode aparecer em várias requisições. Evite registrar prompts e argumentos.

[← Streaming and structured output](03-streaming-structured-output.md) · [Human in the loop →](05-human-in-the-loop.md)
