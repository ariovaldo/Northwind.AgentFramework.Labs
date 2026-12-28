[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 03 · Streaming and structured output

## Quando um fragmento pode ser exibido como resposta?

O fluxo de atualizações do agente pode conter texto, metadados e chamadas de ferramentas. O servidor seleciona os dados destinados ao cliente. Na rota estruturada, o contrato `CustomerSupportResponse` define os campos que o consumidor espera.

## Comparar texto incremental e respostas tipadas

Envie a mesma pergunta sobre 10248 para `/api/support/ollama/stream` e `/api/support/ollama/structured`. Observe quando surge o primeiro texto e quando o objeto completo pode ser lido. O servidor fornece o identificador de sessão.

### Teste de referência

Abra [ApiTests.cs](../../tests/Northwind.Api.Tests/ApiTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 03-streaming-structured-output
dotnet test Northwind.sln --filter "FullyQualifiedName~ApiTests"
```

## Exercício

Procure nos testes o tratamento de respostas inválidas. Explique por que um fragmento JSON isolado pode falhar na desserialização mesmo quando o objeto final é válido.

[← Agent sessions](02-agent-sessions.md) · [Middleware and observability →](04-middleware-observability.md)
