# Northwind · Microsoft Agent Framework

[Português](README.pt-BR.md) · [Architecture](docs/architecture.md) · [Lab notes](LAB.md)

Can a support agent explain when order **10248** was shipped, remember a follow-up question and request approval before changing an order? Build and test these capabilities across ten C# lessons with .NET 10, Ollama and Microsoft Foundry.

> Local learning project. Use synthetic orders and keep all services on localhost. The API and MCP server lack authentication. Foundry can send prompts and order details to Azure and incur charges.

## Start with a test

From the repository root on `main`, use the .NET 10 SDK. This first test exercises domain rules without running a model or database.

```powershell
dotnet test tests/Northwind.Domain.Tests
```

## Run the API locally

Use PowerShell 7.1+, Docker with Linux containers and an available port 1435. Starting SQL Server Developer accepts the [container terms](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker). Use a new development volume and a strong password without quotes or semicolons. Retain the password for subsequent runs.

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host "SQL password" -MaskInput
docker compose up -d --wait sql
$env:ConnectionStrings__Northwind = "Server=127.0.0.1,1435;Database=Northwind;User ID=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
dotnet run --project src/Northwind.Api
```

The Development profile applies migrations. In another terminal, check the seeded order. Expect `Shipped` and a requested date of January 16, 2026.

```powershell
$api = 'http://localhost:5080/api'
Invoke-RestMethod "$api/orders/10248"
```

## Ask the agent

Start Ollama locally. Stop the API with Ctrl+C and run the following in the original terminal so the indexing tool inherits the database connection.

```powershell
ollama pull qwen3.5:2b
ollama pull qwen3-embedding:0.6b
dotnet run --file tools/SqlPolicies.cs -- --index
dotnet run --project src/Northwind.Api
```

In the second terminal, compare the answer with the direct lookup. Model behavior varies. Inspect the tool call if the answer differs.

```powershell
$body = @{ message = 'What is the status of order 10248?' } | ConvertTo-Json
Invoke-RestMethod "$api/support/ollama/ask" -Method Post -ContentType 'application/json' -Body $body
```

For Foundry, configure [User Secrets](LAB.md#local-configuration) and sign in with an Azure identity authorized for your deployment. Replace `ollama` with `foundry` in the request. Ollama still provides local policy embeddings.

Explore the [HTTP examples](src/Northwind.Api/Northwind.Api.http). For MCP, start `dotnet run --project src/Northwind.McpServer` in another terminal. When finished, stop the processes with Ctrl+C and run `docker compose stop sql`.

## Ten lessons

The [study guide](docs/learning-roadmap.md) and exercises are in Portuguese. Each branch captures one stage. To view a lesson locally, run `git switch 01-agent-fundamentals`. Return with `git switch main`.

| Guide | Branch | Practice |
|---|---|---|
| [01 · Agent fundamentals](docs/lessons/01-agent-fundamentals.md) | `01-agent-fundamentals` | Get order facts through a tool |
| [02 · Agent sessions](docs/lessons/02-agent-sessions.md) | `02-agent-sessions` | Continue a conversation |
| [03 · Streaming and structured output](docs/lessons/03-streaming-structured-output.md) | `03-streaming-structured-output` | Compare streamed text with typed responses |
| [04 · Middleware and observability](docs/lessons/04-middleware-observability.md) | `04-middleware-observability` | Trace a request across layers |
| [05 · Human in the loop](docs/lessons/05-human-in-the-loop.md) | `05-human-in-the-loop` | Approve or reject a cancellation |
| [06 · Embeddings and RAG](docs/lessons/06-embeddings-rag.md) | `06-embeddings-rag` | Retrieve relevant policy passages |
| [07 · Advanced tools and MCP](docs/lessons/07-advanced-tools-mcp.md) | `07-advanced-tools-mcp` | Follow a tool call across HTTP |
| [08 · Workflows](docs/lessons/08-workflows.md) | `08-workflows` | Resume work after a timeout |
| [09 · Multi-agent systems](docs/lessons/09-multi-agent-systems.md) | `09-multi-agent-systems` | Compare delegation and review |
| [10 · Provider independence](docs/lessons/10-provider-independence.md) | `10-provider-independence` | Simulate provider failure without repeating a read |
