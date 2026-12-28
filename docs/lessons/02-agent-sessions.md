[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 02 · Agent sessions

## Como responder a uma pergunta sem repetir o número do pedido?

O cliente devolve o `sessionId` recebido no primeiro turno. `SupportAgentSessions` combina o identificador com o nome do agente. Um semáforo serializa as alterações à mesma conversa. A expiração deslizante é de 30 minutos e reiniciar a API limpa o cache.

## Continuar uma conversa

Pergunte pelo pedido 10248. Envie `What is its requested delivery date?` com o mesmo identificador e depois em uma sessão nova. Compare os dados disponíveis em cada execução.

### Teste de referência

Abra [SessionTests.cs](../../tests/Northwind.Infrastructure.Tests/SessionTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 02-agent-sessions
dotnet test Northwind.sln --filter "FullyQualifiedName~SessionTests"
```

## Exercício

Tente usar a sessão com outro provedor. A API deve responder com 404. Discuta por que conhecer um GUID não comprova a identidade do usuário.

[← Agent fundamentals](01-agent-fundamentals.md) · [Streaming and structured output →](03-streaming-structured-output.md)
