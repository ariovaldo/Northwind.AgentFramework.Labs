# Northwind · Microsoft Agent Framework

[English](README.md) · [Arquitetura](docs/architecture.md) · [Caderno de laboratório](LAB.md)

Como um agente de atendimento consulta o pedido **10248**, entende uma pergunta de acompanhamento e pede aprovação antes de alterar um pedido? Explore essas capacidades em dez aulas de C# com .NET 10, Ollama e Microsoft Foundry.

> Projeto para estudo local. Use pedidos fictícios e mantenha os serviços em localhost. A API e o servidor MCP não têm autenticação. O Foundry pode enviar perguntas e dados de pedidos ao Azure e gerar custos.

## Comece por um teste

Na raiz do repositório, use a branch `main` e o SDK do .NET 10. O primeiro teste exercita as regras de domínio sem iniciar um modelo ou banco de dados.

```powershell
dotnet test tests/Northwind.Domain.Tests
```

## Execute a API localmente

Use PowerShell 7.1+, Docker com containers Linux e a porta 1435 livre. Iniciar o SQL Server Developer implica aceitar os [termos do container](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker). Use um volume novo de desenvolvimento e uma senha forte sem aspas nem ponto e vírgula. Guarde a senha para as próximas execuções.

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host "SQL password" -MaskInput
docker compose up -d --wait sql
$env:ConnectionStrings__Northwind = "Server=127.0.0.1,1435;Database=Northwind;User ID=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
dotnet run --project src/Northwind.Api
```

O perfil Development aplica as migrations. Em outro terminal, consulte o pedido inicial. Confira o status `Shipped` e a data solicitada de 16 de janeiro de 2026.

```powershell
$api = 'http://localhost:5080/api'
Invoke-RestMethod "$api/orders/10248"
```

## Consulte o agente

Inicie o Ollama localmente. Pare a API com Ctrl+C e execute os comandos no terminal original para que a ferramenta de indexação receba a conexão do banco.

```powershell
ollama pull qwen3.5:2b
ollama pull qwen3-embedding:0.6b
dotnet run --file tools/SqlPolicies.cs -- --index
dotnet run --project src/Northwind.Api
```

No segundo terminal, compare a resposta com a consulta direta. O comportamento varia conforme o modelo. Se houver divergência, investigue a chamada da ferramenta.

```powershell
$body = @{ message = 'What is the status of order 10248?' } | ConvertTo-Json
Invoke-RestMethod "$api/support/ollama/ask" -Method Post -ContentType 'application/json' -Body $body
```

Para usar o Foundry, configure os [User Secrets](LAB.md#local-configuration) e autentique-se com uma identidade do Azure autorizada no deployment. Troque `ollama` por `foundry` na requisição. O Ollama continua fornecendo os embeddings das políticas.

Explore os [exemplos HTTP](src/Northwind.Api/Northwind.Api.http). Para MCP, execute `dotnet run --project src/Northwind.McpServer` em outro terminal. Ao terminar, pare os processos com Ctrl+C e execute `docker compose stop sql`.

## Dez aulas

O [roteiro de estudo](docs/learning-roadmap.md) reúne os exercícios em português. Cada branch registra uma etapa. Para abrir a primeira, use `git switch 01-agent-fundamentals`. Volte com `git switch main`.

| Guia | Branch | Prática |
|---|---|---|
| [01 · Agent fundamentals](docs/lessons/01-agent-fundamentals.md) | `01-agent-fundamentals` | Consultar um pedido com uma ferramenta |
| [02 · Agent sessions](docs/lessons/02-agent-sessions.md) | `02-agent-sessions` | Continuar uma conversa |
| [03 · Streaming and structured output](docs/lessons/03-streaming-structured-output.md) | `03-streaming-structured-output` | Comparar texto incremental e respostas tipadas |
| [04 · Middleware and observability](docs/lessons/04-middleware-observability.md) | `04-middleware-observability` | Rastrear chamadas entre camadas |
| [05 · Human in the loop](docs/lessons/05-human-in-the-loop.md) | `05-human-in-the-loop` | Aprovar ou recusar um cancelamento |
| [06 · Embeddings and RAG](docs/lessons/06-embeddings-rag.md) | `06-embeddings-rag` | Recuperar trechos de políticas |
| [07 · Advanced tools and MCP](docs/lessons/07-advanced-tools-mcp.md) | `07-advanced-tools-mcp` | Seguir uma chamada de ferramenta via HTTP |
| [08 · Workflows](docs/lessons/08-workflows.md) | `08-workflows` | Retomar o fluxo após uma falha |
| [09 · Multi-agent systems](docs/lessons/09-multi-agent-systems.md) | `09-multi-agent-systems` | Comparar delegação e revisão |
| [10 · Provider independence](docs/lessons/10-provider-independence.md) | `10-provider-independence` | Simular falha sem repetir a consulta |
