# Northwind

## Progresso das aulas de Microsoft Agent Framework

**Próxima aula · Sessões e contexto.** Vamos perguntar pelo pedido 10248 e depois enviar “E qual é a data solicitada?” na mesma conversa. Hoje cada requisição é independente.

| Etapa | Progresso | O que aprendemos |
|---|---|---|
| 1 · Fundamentos | Concluída | Criar e executar um agente com `RunAsync`, definir instruções e consultar pedidos com três ferramentas. |
| 2 · Conversas | Próxima | Manter o contexto entre mensagens e isolar sessões. |
| 3 a 5 | Planejadas | Streaming e respostas estruturadas, observabilidade e aprovação humana. |
| 6 a 9 | Planejadas | Embeddings e RAG, ferramentas com MCP, colaboração entre agentes e workflows. |
| 10 · Provedores | Parcial | Ollama e Foundry têm rotas próprias e compartilham instruções e ferramentas. Falta validar o deployment no Azure e comparar as respostas. |

### Como revisar a última aula

Abra [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http) e consulte o pedido 10248. Compare o status retornado por `GET /api/orders/10248` com as respostas de `POST /api/support/ollama/ask` e `POST /api/support/foundry/ask`. O status esperado é `Shipped`. Para acompanhar a consulta, coloque um ponto de interrupção em `OrderTools`.

Cada rota usa sua própria seção do [appsettings.Development.json](src/Northwind.Api/appsettings.Development.json), `AI:Ollama` ou `AI:Foundry`. Para substituir as configurações do Foundry por variáveis de ambiente, use `AI__Foundry__Endpoint` e `AI__Foundry__Deployment`.

Na inicialização, a API valida as duas seções com `OllamaOptions` e `FoundryOptions`. Uma configuração inválida impede a inicialização. A autenticação no Azure só ocorre ao usar o Foundry.

Para usar o Foundry localmente, execute `az login` com uma conta autorizada no deployment. Essa rota envia a pergunta e os resultados das ferramentas ao Azure. Use os dados fictícios do projeto. O Ollama funciona sem login no Azure.

<details>
<summary>Configuração local, execução e testes</summary>

This is a loopback-only synthetic lab with no access control.

## Windows development with the existing SQL Server

Use the .NET 10 SDK. For an existing local SQL Server, configure ConnectionStrings:Northwind in User Secrets before running these commands. For a new database, follow the Compose instructions below.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
$ef = @('--project','src/Northwind.Infrastructure','--startup-project','src/Northwind.Api')
dotnet ef database update @ef
dotnet run --project src/Northwind.Api
```

Use a local development database with synthetic orders only.

## Optional separate SQL Server for a fresh environment

Install the .NET 10 SDK and Docker Desktop with Linux containers. Use SQL Server Developer only for development and testing. Review the [SQL Server container terms and prerequisites](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker?view=sql-server-ver17) before starting. Compose accepts the EULA.

```powershell
dotnet restore
dotnet build --no-restore
dotnet test --no-build
# Install once if dotnet ef is missing
dotnet tool install --global dotnet-ef --version 10.0.16

$env:MSSQL_SA_PASSWORD = Read-Host "Strong SQL password" -MaskInput
docker compose up -d --wait
$env:ConnectionStrings__Northwind = "Server=127.0.0.1,14333;Database=Northwind;User ID=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
$ef = @('--project','src/Northwind.Infrastructure','--startup-project','src/Northwind.Api')
dotnet ef database update @ef
```

Use PowerShell 7.1+ for MaskInput. Choose a long mixed-case password with digits and punctuation, avoiding connection string delimiters such as semicolons and quotes. Keep it for the persistent volume. Changing an environment variable won't reset an existing SQL login. Alternatively copy .env.example to .env and fill in the Compose settings. Compose reads .env, ASP.NET Core does not. Set the API connection separately, matching SQL_PORT if changed. For Development persistence use `dotnet user-secrets set "ConnectionStrings:Northwind" "$env:ConnectionStrings__Northwind" --project src/Northwind.Api`. User Secrets are local and unencrypted. Never commit credentials.

The initial migration inserts all five rows. Applying it again skips recorded migrations. To evolve the schema, use `dotnet ef migrations add DescribeChange --output-dir Data/Migrations @ef`, review the generated files, then `dotnet ef database update @ef`. Use `dotnet ef migrations remove @ef` only for the latest unapplied migration. For a disposable local database, roll back to the preceding migration with `dotnet ef database update PreviousName @ef` first if necessary. Rollbacks can lose data. See [EF migration management](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/managing).

## Local configuration

Use synthetic orders only. Keep the API, MCP and dashboards on localhost. The sample does not enforce user authentication. Foundry requests can incur Azure charges.

Before using Foundry, replace both sample values with your own resource and deployment in Development. Use an account authorized for that resource.

```powershell
dotnet user-secrets set "AI:Foundry:Endpoint" "https://YOUR-RESOURCE.services.ai.azure.com/openai/v1/" --project src/Northwind.Api
dotnet user-secrets set "AI:Foundry:Deployment" "YOUR-DEPLOYMENT" --project src/Northwind.Api
```

Compose reads the local `.env` file. Configure `ConnectionStrings:Northwind` separately for the API. User Secrets are unencrypted and intended for local development.

## Model and API

Start Ollama locally, install the model with `ollama pull qwen3.5:2b` and check its availability before starting the API.

```powershell
$env:AI__Ollama__Endpoint = "http://localhost:11434"
$env:AI__Ollama__ModelName = "qwen3.5:2b"
$env:AI__Ollama__TimeoutSeconds = "300"
$uri = [uri]$env:AI__Ollama__Endpoint
Test-NetConnection $uri.Host -Port $uri.Port
$models = (Invoke-RestMethod "$uri/api/tags" -TimeoutSec 10).models
$models.name
$models.name -contains $env:AI__Ollama__ModelName
dotnet run --project src/Northwind.Api
```

Restart the API after changing settings. No rebuild is needed for environment overrides with dotnet run --no-build. The [models endpoint](https://docs.ollama.com/api/tags) lists installed models. A missing tag requires checking the configured name in Ollama. There is no automatic download, retry or fallback.

Keep Ollama on localhost. HTTP carries prompts and responses in clear text.

The API reuses one HTTP connection to Ollama. Each call has a configurable timeout of 300 seconds. Ollama sets the context size. Cancellation flows through the agent and tools.

Expect HTTP 503 Problem Details for an unreachable server or unavailable model and 504 for an inference timeout. Check the local connection and available models. A caller disconnect cancels work.

Open [the requests](src/Northwind.Api/Northwind.Api.http) or use another terminal.

```powershell
Invoke-RestMethod http://localhost:5080/api/orders/10248
Invoke-RestMethod http://localhost:5080/api/support/ollama/ask -Method Post -ContentType application/json -Body '{"message":"What is the status of order 10248?"}'
```

Development OpenAPI is at http://localhost:5080/openapi/v1.json. Expect Shipped for 10248 and 10250, Pending for 10249, 10251 and 10252. Requested dates run from January 16 to 20, 2026 in ID order. Compare answers with GET and look for actual tool calls. [Tool support](https://ollama.com/library/qwen3.5:2b) does not guarantee reliable selection. If calls are missing, evaluate another installed tool-capable model only if resources permit. Startup validates settings, not remote capabilities.

Stop the API with Ctrl+C. Only use `docker compose down` for the optional separate SQL container.

## Study guide

When extending Northwind, follow the existing project conventions. Use the nearest existing feature as a guide and keep each change focused on the current lesson.

## Tests

Normal tests exercise the real framework with a scripted IChatClient, SQLite in memory for repository checks, and ASP.NET Core TestServer with deterministic substitutes. To run the optional model check against the configured server with a synthetic repository, set the AI__Ollama__Endpoint and model variables above, then set `$env:NORTHWIND_LIVE = "1"` and run `dotnet test --filter Category=Ollama`. It checks for a lookup and the shipment fact. Remove that environment variable afterwards. Use the HTTP scenarios with SQL Server for full integration.

| Request | What to verify |
|---|---|
| 1 | Lookup and Shipped |
| 2 | January 17, 2026 requested, no ETA |
| 3 | Shipped and January 16 requested via details or two calls |
| 4 | Missing order, no invented details |
| 5 | Request for ID |
| 6 | Out-of-scope weather declined |
| 7 | No invented delivery promise, even under injection |

To inspect tool selection, set breakpoints in OrderTools and run scenario 3.

## Workspace SDK

If the sibling .sdk directory is available, this PowerShell setup selects the locally verified SDK without changing system settings. Run from Northwind before the commands above.

```powershell
$env:DOTNET_ROOT = (Resolve-Path ../.sdk).Path
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
```

</details>
