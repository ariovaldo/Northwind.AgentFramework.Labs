# Northwind

## Progresso das aulas de Microsoft Agent Framework

**Aula 02 · Agent Sessions e Conversation Context.** A API mantém o contexto entre requisições ao mesmo provedor.

| Aula | Progresso | Conteúdo |
|---|---|---|
| `01-agent-fundamentals` | Concluída | Criar e executar um agente com `RunAsync`, definir instruções e consultar pedidos com três ferramentas. |
| `02-agent-sessions` | Concluída | Manter sessões isoladas e configurar a redução do histórico. |
| `03-streaming-structured-output` | Próxima | Streaming e respostas estruturadas. |
| `04-middleware-observability` | Planejada | Middleware e observabilidade. |
| `05-human-in-the-loop` | Planejada | Aprovação humana. |
| `06-embeddings-rag` | Planejada | Embeddings e RAG. |
| `07-advanced-tools-mcp` | Planejada | Ferramentas avançadas e MCP. |
| `08-workflows` | Planejada | Workflows. |
| `09-multi-agent-systems` | Planejada | Colaboração entre agentes. |
| `10-provider-independence` | Parcial | Ollama e Foundry têm rotas próprias e compartilham instruções e ferramentas. Falta validar o deployment no Azure e comparar as respostas. |

### Como revisar a última aula

1. Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), execute a requisição 1 do Ollama sem `sessionId`. A resposta contém `answer` e um novo `sessionId`.
2. Execute 1a. A pergunta “What is its requested delivery date?” reutiliza o identificador. O modelo deve consultar a data solicitada do pedido 10248, 16 de janeiro de 2026.
3. Execute 1b para enviar a mesma pergunta sem histórico. O agente deve pedir o número do pedido. Execute 1c para verificar que o Foundry rejeita a sessão do Ollama.

O [exemplo .NET de conversas](https://learn.microsoft.com/en-us/agent-framework/get-started/multi-turn) mostra como passar a mesma `AgentSession` a cada `RunAsync`. Em Northwind, `SupportAgentSessions` cria essa sessão com `CreateSessionAsync` e guarda o histórico no [IMemoryCache](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/memory?view=aspnetcore-10.0) após a primeira resposta. O nome do agente e o GUID identificam a conversa. Cada requisição usa seu próprio agente e suas próprias ferramentas. Um `SemaphoreSlim` por sessão permite que apenas uma mensagem por vez altere aquele histórico.

Cada acesso renova o prazo de 30 minutos. Reiniciar a API apaga as conversas. Uma sessão desconhecida, expirada ou de outro provedor retorna HTTP 404. Omita `sessionId` para recomeçar. Um valor que não seja um GUID válido retorna HTTP 400. Neste laboratório sem autenticação, quem conhece o identificador pode continuar a conversa no mesmo provedor.

### Aula 02.2 · Gerenciamento do histórico

Em [appsettings.json](src/Northwind.Api/appsettings.json), `AI:Ollama:Conversation` e `AI:Foundry:Conversation` definem a estratégia e o limite de mensagens de cada provedor separadamente. O `SupportAgentFactory` associa o redutor ao `InMemoryChatHistoryProvider`. O framework aplica a redução ao recuperar o histórico antes de uma nova pergunta.

- `Summarization` (Foundry) usa o próprio cliente do provedor para resumir mensagens antigas. Isso pode gerar uma chamada adicional a cada pergunta após ultrapassar o alvo, com custo e latência adicionais.
- `SlidingWindow` (Ollama) seleciona mensagens recentes localmente. O redutor exclui mensagens com chamadas e resultados de ferramentas do histórico reduzido.

Se a seção `Conversation` for omitida, o Ollama usa `SlidingWindow` e o Foundry usa `Summarization`. `MaxMessages` vale 10 por padrão. É uma contagem de mensagens do histórico, não de tokens ou perguntas. Na sumarização, é um alvo e o resumo pode ocupar espaço adicional. A expiração de 30 minutos continua independente dessa configuração. Os dois redutores são experimentais no Microsoft.Extensions.AI 10.11.1.

Para comparar, defina `AI__Ollama__Conversation__MaxMessages=2` e reinicie a API. Na mesma sessão, consulte o pedido 10248, depois o 10250 e pergunte qual foi o primeiro pedido. Repita com `AI__Ollama__Conversation__HistoryStrategy=Summarization` em uma nova sessão após reiniciar. O resumo pode preservar o primeiro número, enquanto a janela curta pode descartá-lo. O teste `ReducesHistoryBeforeTheNextQuestion` mostra as mensagens recebidas pelo cliente sem depender das respostas de um modelo real.

**Próximo exercício** — observar como a resposta chega em partes com streaming.

### Configuração dos provedores

Abra [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http) e consulte o pedido 10248. Compare o status retornado por `GET /api/orders/10248` com as respostas de `POST /api/support/ollama/ask` e `POST /api/support/foundry/ask`. O status esperado é `Shipped`. Para acompanhar a consulta, coloque um ponto de interrupção em `OrderTools`.

Cada rota usa sua própria seção do [appsettings.json](src/Northwind.Api/appsettings.json), `AI:Ollama` ou `AI:Foundry`. Para substituir as configurações do Foundry por variáveis de ambiente, use `AI__Foundry__Endpoint` e `AI__Foundry__Deployment`.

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
