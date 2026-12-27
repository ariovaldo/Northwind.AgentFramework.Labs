# Northwind

## Progresso das aulas de Microsoft Agent Framework

**Aula 05.3 · Aprovação humana pela API.** Retomada da conversa validada localmente com clientes simulados.

| Aula | Progresso | Conteúdo |
|---|---|---|
| `01-agent-fundamentals` | Concluída | Criar e executar um agente com `RunAsync`, definir instruções e consultar pedidos com três ferramentas. |
| `02-agent-sessions` | Concluída | Manter sessões isoladas e configurar a redução do histórico. |
| `03-streaming-structured-output` | Implementada | Streaming e respostas híbridas. Validação com modelos reais pendente. |
| `04-middleware-observability` | Em andamento | 04.1 concluída. 04.2 implementada com validação local e cliente simulado. |
| `05-human-in-the-loop` | Implementada | 05.1 a 05.3 validadas localmente. Próximo exercício · Revisar o fluxo HTTP com um provedor real. |
| `06-embeddings-rag` | Planejada | Embeddings e RAG. |
| `07-advanced-tools-mcp` | Planejada | Ferramentas avançadas e MCP. |
| `08-workflows` | Planejada | Workflows. |
| `09-multi-agent-systems` | Planejada | Colaboração entre agentes. |
| `10-provider-independence` | Parcial | Ollama e Foundry têm rotas próprias e compartilham instruções e ferramentas. Falta validar o deployment no Azure e comparar as respostas. |

### Como revisar a Aula 02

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

### Aula 03.1 · Streaming

Compare o [exemplo .NET da Microsoft](https://learn.microsoft.com/en-us/agent-framework/get-started/your-first-agent) com `SupportAgentSessions`. Em `RunAsync`, o await entrega a resposta completa. Em `RunStreamingAsync`, cada avanço do `await foreach` espera a próxima atualização. O tamanho dos trechos varia. Uma chamada de ferramenta pode produzir várias atualizações sem texto público enquanto o framework consulta o pedido e envia o resultado ao modelo.

A Application expõe `IAsyncEnumerable<SupportReply>`. Uma sequência vazia indica sessão desconhecida. A Infrastructure compartilha cache, semáforo e histórico com o fluxo convencional. Só repassa texto do assistente, sem serializar os objetos de IA. O filtro distingue tipos de conteúdo, mas não consegue reconhecer informações internas que o modelo escreva como texto comum.

A Api envia NDJSON, um objeto JSON por linha. Isso permite usar POST com o mesmo corpo de `ask`. SSE também suporta eventos, mas o EventSource do navegador usa GET. Texto puro dificultaria distinguir conclusão de desconexão.

1. Inicie a API e execute no PowerShell com curl sem buffer.
   ```powershell
   '{"message":"What is the status of order 10248?"}' | curl.exe -N -H "Content-Type: application/json" --data-binary '@-' http://localhost:5080/api/support/ollama/stream
   ```
2. No Postman, use POST na mesma URL e Body → raw → JSON com o mesmo objeto. Envie e examine as linhas na visualização Raw. Se o cliente agrupar a saída, use curl para observar o tempo de chegada. Repita substituindo `ollama` por `foundry` com acesso ao Azure.
3. Concatene os campos `text` das linhas `delta` sem adicionar espaços. Copie o `sessionId` de `done` para um POST em `/api/support/ollama/ask` com `{"sessionId":"<guid>","message":"What is its requested delivery date?"}`. Confira 16 de janeiro de 2026. Para o sentido inverso, execute a consulta inicial de cada provedor e o respectivo stream follow-up em Northwind.Api.http.
4. Antes da primeira linha, sessão ausente no cache resulta em 404, timeout em 504 e falha do serviço em 503. Depois, o status HTTP já está enviado. Uma linha `error` ou o fim da conexão sem `done` indica resposta incompleta. Interrompa curl com Ctrl+C e repita com uma sessão existente para verificar a liberação do semáforo.

Para depurar, pare em `SupportController.StreamAsync` no início da enumeração, em `SupportAgentSessions.StreamAsync` no acesso ao semáforo e no filtro de conteúdo, em `OrderTools` na consulta e em `WriteLineAsync` na escrita. Observe o papel e os tipos em `update.Contents`. Confira o `finally` ao cancelar. O cache só recebe sessões novas após a execução completa.

### Aula 03.2 · Structured Output

No [exemplo .NET da Microsoft](https://learn.microsoft.com/agent-framework/agents/structured-outputs?pivots=programming-language-csharp), `RunAsync<T>` gera o schema a partir do tipo C# e entrega o objeto em `Result`. Desde a Aula 05.3, `SupportAgentSessions` fornece o schema de `CustomerSupportResponse` explicitamente e verifica as aprovações antes de ler `Result`. O identificador de sessão é fornecido pela aplicação.

Execute os exemplos structured em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http) ou use o Postman com POST em `/api/support/ollama/structured`, Body → raw → JSON.

```json
{"message":"What is the status and requested delivery date of order 10248?"}
```

Exemplo de resposta possível.

```json
{
  "sessionId": "f253c05b-1374-47e3-a35c-bfb69efab257",
  "answer": {
    "message": "Order 10248 has shipped.",
    "orders": [{"orderId":10248,"status":"Shipped","requestedDeliveryDate":"2026-01-16"}],
    "followUpSuggestions": ["Can you check another order?"]
  }
}
```

1. Compare os pedidos 10248 e 10249 com os respectivos GETs. Experimente também uma saudação e um pedido inexistente. Nesses dois casos espere `orders: []`. As sugestões podem ser vazias.
2. Envie o mesmo corpo com o `sessionId` recebido para `/api/support/ollama/structured/stream`. Pergunte qual pedido foi enviado. Use curl com `-N` como na Aula 03.1. Cada `delta.text` traz um fragmento provisório de JSON. Consuma o objeto completo em `done.answer`. Volte ao `/ask` na mesma sessão para verificar o histórico.
3. Repita com `foundry` e uma nova sessão. Confirme no breakpoint de `OrderTools` se o modelo realmente consultou os dados. O suporte à combinação de ferramentas e schema depende do modelo e do provedor. Os testes determinísticos simulam o cliente de IA.
4. Em `SupportAgentSessions.StreamAsync`, inspecione `ChatResponseFormat.ForJsonSchema<CustomerSupportResponse>` e a montagem por `ToAgentResponse()`. Apenas o fluxo estruturado guarda as atualizações para obter o resultado tipado ao final. O schema é definido por execução, preservando as outras rotas e os redutores.

O método `Validate` verifica campos obrigatórios, status, identificadores e datas. JSON inválido ou campos incompatíveis geram HTTP 502 antes do início da resposta ou `error` com código `invalid_response` após o primeiro fragmento. Descarte os fragmentos sem `done`. A validação de formato não compara os valores com o banco.

A validação dos quatro cenários com modelos reais ainda é parcial. O exercício da Aula 04.1.4 inclui uma resposta estruturada do Foundry.

### Aula 04.1.1 · Agent Middleware

Como no [exemplo .NET da Microsoft](https://learn.microsoft.com/en-us/agent-framework/agents/middleware/?pivots=programming-language-csharp), `SupportAgentFactory` usa `AsBuilder().Use(...).Build()` para envolver a execução inteira do agente. O [AgentMiddleware](src/Northwind.Infrastructure/AI/Middleware/AgentMiddleware.cs) usa `ILogger<AgentMiddleware>` para registrar o nome do agente no início e no fim, sem gravar o conteúdo da conversa. O bloco `finally` também roda em caso de falha, cancelamento ou descarte antecipado do enumerador. Por isso, `ended` indica encerramento e não garante sucesso.

1. Depure o teste `RunsAgentAndReturnsStructuredResultToModel` com `stream` falso e verdadeiro. O cliente simulado recebe duas chamadas e a ferramenta consulta o pedido uma vez. Confira em `events` que a execução do agente gera apenas um par de mensagens.
2. Em `RunAsync`, inspecione `messages` e `response`. Em `RunStreamingAsync`, pare no `yield return` para ver cada atualização seguir para o consumidor sem acumular a resposta. Em `SharesHistoryAndReleasesSessionAfterInterruptedStream`, observe o `finally` após cancelar.
3. Execute `StructuredTurnUsesSchemaToolsAndSharedHistory` para verificar que o schema e o histórico continuam funcionando nos dois modos. Esses exercícios usam apenas testes locais.

### Aula 04.1.2 · Function Calling Middleware

Em `SupportAgentFactory`, `.Use(functionMiddleware.InvokeAsync)` registra um único método para as três ferramentas, inclusive em streaming. Como no [exemplo .NET da Microsoft](https://learn.microsoft.com/en-us/agent-framework/agents/middleware/?pivots=programming-language-csharp), o framework fornece o contexto da invocação e o delegado `next` que dá continuidade à chamada.

1. Depure `RunsAgentAndReturnsStructuredResultToModel` nos dois modos. Em [FunctionCallingMiddleware](src/Northwind.Infrastructure/AI/Middleware/FunctionCallingMiddleware.cs), pare antes de `await next(context, cancellationToken)` e examine `context.Function.Name` e `context.Arguments`. Confira o pedido 10248.
2. Em `return result`, inspecione o resultado enviado de volta ao framework. O logger registra apenas o nome da ferramenta e o início e fim da invocação. O `finally` também roda quando a chamada falha.
3. Em `StructuredTurnUsesSchemaToolsAndSharedHistory`, compare a consulta estruturada com a mensagem seguinte, `Next`. A primeira gera dois registros de função. A segunda recebe uma resposta direta do cliente simulado e não gera nenhum.

### Aula 04.1.3 · Chat Client Middleware

Em `SupportAgentFactory`, o builder do cliente registra [ChatClientMiddleware](src/Northwind.Infrastructure/AI/Middleware/ChatClientMiddleware.cs) antes de criar o agente. A sobrecarga compartilhada de `ChatClientBuilder.Use` executa o mesmo método nos fluxos convencional e streaming. O middleware repassa mensagens, opções e cancelamento a `next` e registra o início e o fim de cada chamada. O redutor de sumarização continua usando o cliente original, portanto suas chamadas ficam fora desses logs.

### Aula 04.1.4 · Integração e revisão

Depure `RunsAgentAndReturnsStructuredResultToModel` em ambos os modos e examine `events`. O teste verifica a ordem dos oito registros. O agente inicia, o cliente recebe uma solicitação de ferramenta do modelo simulado, a ferramenta consulta o pedido e o cliente envia o resultado ao modelo para obter a resposta final. O agente então encerra a execução. Cada chamada ao cliente gera um par de registros, independentemente do número de fragmentos.

Os três middlewares registram somente início e fim, sem incluir mensagens, argumentos ou resultados. O tratamento das exceções específicas do Foundry continua no adaptador do provedor.

Na validação com o Foundry, os logs mostraram uma chamada a `GetOrderStatus` em streaming e duas chamadas a `GetOrderDetails` na execução convencional. A resposta estruturada retornou os pedidos 10248 (`Shipped`) e 10249 (`Pending`).

### Aula 04.2 · Observabilidade

O [Agent Framework](https://learn.microsoft.com/en-us/agent-framework/agents/observability) cria spans e métricas com `UseOpenTelemetry` em `SupportAgentFactory`. A versão 1.19.0 instrumenta automaticamente o cliente quando ele ainda não foi instrumentado. Aqui registramos o cliente explicitamente com outra fonte para separar as métricas. A [configuração da Infrastructure](src/Northwind.Infrastructure/Observability/DependencyInjection.cs) registra as fontes e medidores `Northwind.AI` e `Northwind.Chat`, instrumenta o ASP.NET Core e exporta traces, métricas e logs do `ILogger` por OTLP/gRPC. A Api chama `AddObservability` separadamente de `AddInfrastructure`.

#### 04.2.1 · Dashboards locais

Na raiz de Northwind, com Docker Desktop em modo Linux, execute os comandos abaixo. O perfil `observability` é opcional. Selecionar os serviços pelo nome mantém o SQL parado se ele ainda não estiver em execução.

```powershell
docker compose up -d aspire grafana
docker compose ps aspire grafana
docker compose logs aspire
```

| Serviço | Interface local | OTLP gRPC | OTLP HTTP |
|---|---|---|---|
| [Aspire standalone](https://aspire.dev/dashboard/standalone/) | [Aspire](http://127.0.0.1:18888) | 4317 | 4318 |
| [Grafana LGTM](https://grafana.com/docs/opentelemetry/docker-lgtm/) | [Grafana](http://127.0.0.1:3000) | 14317 | 14318 |

Use o token mostrado nos logs do Aspire para entrar e mantenha-o privado. As portas estão restritas ao loopback. Trate os dados como temporários de desenvolvimento.

#### 04.2.2 · Exportação e teste sem modelo

Execute `dotnet test --filter FullyQualifiedName~ObservabilityTests` para inspecionar spans e medições em memória sem Docker. Para enviar uma consulta sintética do agente `NorthwindDemo` aos dois dashboards, aguarde a inicialização dos containers e use os comandos abaixo.

```powershell
$env:NORTHWIND_OTLP = "1"
try {
    dotnet test tests/Northwind.Infrastructure.Tests --filter Category=Dashboards
} finally {
    Remove-Item Env:NORTHWIND_OTLP
}
```

O teste usa cliente e repositório simulados. A conclusão do envio pelo SDK não garante a ingestão. Confira os registros nas interfaces. Para habilitar a exportação da Api em Development, use `$env:Observability__Enabled = "true"` antes de iniciar a Api. Remova a variável e reinicie para voltar ao padrão desativado. Os destinos estão em [appsettings.Development.json](src/Northwind.Api/appsettings.Development.json). Para testar só um dashboard, inicie o serviço pelo nome e deixe vazio o endereço do outro. No teste opcional, use `NORTHWIND_OTLP` com o valor `Aspire` ou `Grafana` para enviar a apenas um dos destinos locais e `1` para ambos.

#### 04.2.3 e 04.2.4 · Tracing e correlação

No Aspire, abra Traces e localize a operação `invoke_agent`. No Grafana, use Explore com Tempo e procure pelo mesmo TraceId. Compare os spans de duas operações `chat` com o span intermediário `execute_tool GetOrderStatus`. A duração do span mede o tempo da ferramenta. Na Api há também um span HTTP. O teste sintético chama o agente diretamente.

Compare os registros estruturados dos middlewares em Logs no Aspire e no Loki pelo Grafana. O TraceId agrupa uma execução e o SpanId identifica a operação ativa. O SessionId pode atravessar várias execuções. A captura de conteúdo sensível da IA fica desativada. As chamadas diretas do redutor de sumarização ficam fora da instrumentação do agente.

#### 04.2.5 e 04.2.6 · Duração, tokens e painel

No Aspire, inspecione `gen_ai.client.operation.duration` e `gen_ai.client.token.usage`. A consulta simulada usa 17 tokens de entrada e 3 de saída em cada chamada. O agente agrega 34 e 6. Confira os totais nos atributos do span `invoke_agent`. As duas bibliotecas rotulam as métricas como `chat`. Para evitar contar tokens duas vezes, uma View do SDK preserva apenas a duração do agente como `northwind.agent.duration` e mantém as métricas do cliente, incluindo tokens. Provedores reais podem omitir esses dados.

No Grafana, abra [Northwind · Agentes](http://127.0.0.1:3000/d/northwind-agents). O painel usa as séries acumuladas do processo para mostrar execuções, tokens e duração média. Aguarde a exportação periódica ao usar a Api. Para encerrar apenas os dashboards, execute `docker compose stop aspire grafana`.

### Aula 05.1.1 · Interrupção antes da execução

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter RequestsApprovalBeforeInvokingTool`. Em [FunctionApprovalTests.cs](tests/Northwind.Infrastructure.Tests/FunctionApprovalTests.cs), o cliente simulado pede o status do pedido 10248. Somente nesse teste, `ApprovalRequiredAIFunction` protege a consulta. As três consultas da aplicação continuam automáticas.

Pare após o primeiro `RunAsync`. Como no [exemplo .NET da Microsoft](https://github.com/microsoft/agent-framework/blob/main/dotnet/samples/02-agents/Agents/Agent_Step01_UsingFunctionToolsWithApprovals/Program.cs), procure `ToolApprovalRequestContent` nos conteúdos das mensagens. Inspecione `request.ToolCall` e confira o nome da função e o argumento `orderId`. A execução já devolveu o controle à aplicação e `repository.Reads` continua em zero.

### Aula 05.1.2 · Aprovação e continuação na mesma sessão

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter InvokesToolAfterApprovalInSameSession`. Em `FunctionApprovalTests.cs`, pare em `request.CreateResponse(true)`. O teste simula a decisão humana e cria um `ToolApprovalResponseContent` vinculado à solicitação original. Nesse ponto, `repository.Reads` ainda vale zero.

O segundo `RunAsync` recebe a decisão em uma `ChatMessage` com papel `User` e reutiliza a mesma `AgentSession`. No cliente simulado, inspecione o `FunctionResultContent` da chamada `call1`. O resultado é `Shipped` e o repositório foi consultado uma única vez.

### Aula 05.1.3 · Rejeição e continuação na mesma sessão

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter DoesNotInvokeToolAfterRejection`. Em `FunctionApprovalTests.cs`, compare `request.CreateResponse(false, reason)` com a aprovação da etapa anterior. Nos dois casos, a aplicação envia a decisão à mesma sessão pelo segundo `RunAsync`.

No cliente simulado, pare em `Assert.Contains(reason, result.Result?.ToString())`. O próprio framework gera um `FunctionResultContent` para a chamada `call1` com o motivo da recusa. A conversa continua e `repository.Reads` permanece em zero. A resposta final em inglês vem do cliente simulado.

### Aula 05.2 · Cancelamento de pedidos

Em `SupportAgentFactory`, somente `CancelOrderAsync` recebe `ApprovalRequiredAIFunction`. As três consultas continuam automáticas. A decisão vem da aplicação por `request.CreateResponse`. Declarar aprovação no texto da conversa não libera a ferramenta.

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter CancellationRequiresApprovalAndPendingOrder`. O teste usa a fábrica real, um cliente simulado e SQLite em memória. Compare a aprovação e a rejeição para o pedido 10249. Mesmo com aprovação, o pedido enviado 10248 permanece intacto e o pedido inexistente 999999 retorna `Order not found`.

Após aprovação, `OrderService` carrega o pedido e `Order.TryCancel` aceita apenas pedidos pendentes. O repositório grava a data UTC somente se o pedido ainda estiver pendente. Uma segunda tentativa não sobrescreve a data original.

**Banco existente** — A migration `AddOrderCancelledDate` adiciona a coluna opcional `Orders.CancelledDate`. As consultas pelo EF Core também precisam dessa coluna. Os testes em memória não aplicam a migration ao SQL Server.

### Aula 05.3 · Aprovação pela API

Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), use `cancelRequest` para solicitar o cancelamento de 10249. Confira `approvals[].functionName` e `arguments.orderId` antes de decidir. Comece pela rejeição. Para aprovar, faça uma nova solicitação. **A aprovação de um pedido pendente altera o banco configurado.**

Em `/ask` e `/structured`, a resposta pendente tem `sessionId`, `answer: null` e `approvals`. Em ambos os streams, o evento terminal `approval_required` encerra a conexão sem `done`. Envie um POST para `/api/support/ollama/approvals` ou `/api/support/foundry/approvals` no mesmo provedor. Inclua a sessão e uma decisão por solicitação com `approvalId`, `approved` e, opcionalmente, `reason`. O servidor usa as chamadas originais e devolve JSON com a resposta textual ou estruturada, ou um novo lote de aprovações.

| HTTP | Situação |
|---|---|
| 400 | Corpo inválido ou lote incompleto |
| 404 | Sessão ausente, provedor diferente ou aprovação desconhecida |
| 409 | Decisão repetida ou nova mensagem durante uma pendência |
| 410 | Aprovação expirada após cinco minutos em uma sessão ainda ativa |

O semáforo protege a decisão dentro de uma instância. A API consome o lote antes de retomar o agente. Se a resposta falhar após a execução, consulte o status do pedido antes de tentar novamente. Reiniciar o processo descarta sessões e pendências. Este laboratório não autentica o aprovador. Proteja os identificadores.

Depure `ResumesApprovalAcrossRequests` e `ValidatesEntireBatchBeforeResuming` sem provedor externo. Em `SupportAgentSessions`, acompanhe `Capture` e `Resolve`. Os logs registram solicitações, decisões e expirações detectadas no próximo acesso. Compare com o log de execução da ferramenta no middleware.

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

In Development, the API applies pending migrations before accepting requests. EF Core creates the configured database if needed and the SQL Server login has permission. Check the target connection before starting. Set `Database__ApplyMigrations=false` to skip this step. Other environments always require a separate migration step.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/Northwind.Api
```

Use a local development database with synthetic orders only.

## Optional separate SQL Server for a fresh environment

Install the .NET 10 SDK and Docker Desktop with Linux containers. Use SQL Server Developer only for development and testing. Review the [SQL Server container terms and prerequisites](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker?view=sql-server-ver17) before starting. Compose accepts the EULA. Set MSSQL_SA_PASSWORD before creating the SQL container. Only SQL Server requires this variable, so dashboard commands can run without it.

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
# Optional manual update before starting the API in Development
# dotnet ef database update @ef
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
