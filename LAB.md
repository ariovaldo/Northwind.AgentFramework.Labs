# Northwind

Para carregar a base de conhecimento após clonar o projeto, siga [Como indexar as políticas com Ollama](#como-indexar-as-políticas-com-ollama).

## Progresso das aulas de Microsoft Agent Framework

**[Módulo 10 · Provider Independence](#módulo-10--provider-independence) concluído.** Para revisar, depure a troca de provedor na [Aula 10.5](#aula-105--resiliência-e-fallback-em-consultas-de-leitura) e confira quantas vezes o agente lê o pedido.

| Aula | Progresso | Conteúdo |
|---|---|---|
| `01-agent-fundamentals` | Concluída | Criar e executar um agente com `RunAsync`, definir instruções e consultar pedidos com três ferramentas. |
| `02-agent-sessions` | Concluída | Manter sessões isoladas e configurar a redução do histórico. |
| `03-streaming-structured-output` | Implementada | Validação real parcial. A 10.3 comparou respostas estruturadas com e sem streaming no Ollama e no Foundry. |
| `04-middleware-observability` | Em andamento | 04.1 concluída. Na 04.2, testes locais com cliente simulado. No módulo 10, análise de traces reais no Grafana Tempo. |
| `05-human-in-the-loop` | Implementada | 05.1 a 05.3 validadas localmente. Próximo exercício · Revisar o fluxo HTTP com um provedor real. |
| `06-embeddings-rag` | Concluída | 06.4 · RAG integrado ao SupportAgent. A 06.3.2 · Knowledge Management API permanece adiada. |
| `07-advanced-tools-mcp` | Concluída | 07.5.3 validada com falhas simuladas e API desligada no Inspector. 07.5.4 fica como melhoria futura. |
| `08-workflows` | Concluída | 08.1 a 08.8 · Consultas, mensagens tipadas, sequência, condições, concorrência, orquestração de agentes e checkpoints. |
| `09-multi-agent-systems` | Concluída | 09.1 a 09.5 · Handoff, Group Chat, Magentic e avaliação comparativa. |
| `10-provider-independence` | Concluída | 10.1 a 10.5 · IChatClient, DI, capacidades dos modelos, avaliação comparativa e fallback simulado. |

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

Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), confira primeiro `GET /api/orders/10249`. Se o pedido já estiver cancelado, escolha um pedido fictício com status `Pending` e ajuste o ID em `cancelRequest`. Confira `approvals[].functionName` e `arguments.orderId` antes de decidir. Comece pela rejeição. Para aprovar, faça uma nova solicitação. **A aprovação de um pedido pendente altera o banco configurado.**

Em `/ask` e `/structured`, a resposta pendente tem `sessionId`, `answer: null` e `approvals`. Em ambos os streams, o evento terminal `approval_required` encerra a conexão sem `done`. Envie um POST para `/api/support/ollama/approvals` ou `/api/support/foundry/approvals` no mesmo provedor. Inclua a sessão e uma decisão por solicitação com `approvalId`, `approved` e, opcionalmente, `reason`. O servidor usa as chamadas originais e devolve JSON com a resposta textual ou estruturada, ou um novo lote de aprovações.

| HTTP | Situação |
|---|---|
| 400 | Corpo inválido ou lote incompleto |
| 404 | Sessão ausente, provedor diferente ou aprovação desconhecida |
| 409 | Decisão repetida ou nova mensagem durante uma pendência |
| 410 | Aprovação expirada após cinco minutos em uma sessão ainda ativa |

O semáforo protege a decisão dentro de uma instância. A API consome o lote antes de retomar o agente. Se a resposta falhar após a execução, consulte o status do pedido antes de tentar novamente. Reiniciar o processo descarta sessões e pendências. Este laboratório não autentica o aprovador. Proteja os identificadores.

Depure `ResumesApprovalAcrossRequests` e `ValidatesEntireBatchBeforeResuming` sem provedor externo. Em `SupportAgentSessions`, acompanhe `Capture` e `Resolve`. Os logs registram solicitações, decisões e expirações detectadas no próximo acesso. Compare com o log de execução da ferramenta no middleware.

### Aula 06.1 · Embeddings Fundamentals

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter EmbeddingTests` e depure [EmbeddingTests.cs](tests/Northwind.Infrastructure.Tests/EmbeddingTests.cs). O exercício funciona sem API ou servidor de inferência.

1. Em `GeneratesEmbeddingWithExpectedDimensions`, acompanhe `GenerateVectorAsync` até o gerador simulado. Cada texto recebe um vetor de dois números. A quantidade de componentes (`vector.Length`) é a dimensionalidade.
2. Em `GeneratesEmbeddingsForMultipleInputs`, veja como `GenerateAsync` devolve um embedding por entrada. Inspecione a propriedade `Vector` de cada resultado.
3. Em `ComparesSimulatedVectorsByCosineSimilarity`, pare na asserção. O cosseno mede o alinhamento de dois vetores não nulos. Para “Where is my order?”, o resultado é 1 com a própria pergunta, aproximadamente 0,994 com a pergunta sobre rastreamento e 0 com a de devolução. Esses valores decorrem dos vetores escolhidos no teste. Não medem a qualidade de um modelo nem representam probabilidades.

#### Comparação manual com o Ollama

O [Ollama](https://docs.ollama.com/capabilities/embeddings) recebeu as cinco frases em lote. O `qwen3-embedding:0.6b` produziu 1.024 componentes por frase. Comparando com “Where is my order?”, obtivemos 1,0000 para a própria pergunta, 0,8876 para a tradução, 0,6279 para rastreamento, 0,5238 para horário de atendimento e 0,5103 para devolução. A tradução ficou mais próxima que a pergunta sobre rastreamento, mesmo em outro idioma.

Para repetir com o SDK .NET 10, salve o exemplo em `bin/Compare06.cs` na raiz de Northwind (pasta ignorada pelo Git) e execute `dotnet run --file bin/Compare06.cs -c Release`. Ajuste o endereço do Ollama local se necessário. A referência reutiliza os pacotes da Infrastructure sem iniciar a API.

```csharp
#:property PublishAot=false
#:project ../src/Northwind.Infrastructure/Northwind.Infrastructure.csproj
using Microsoft.Extensions.AI;
using OllamaSharp;
using System.Numerics.Tensors;

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), "qwen3-embedding:0.6b");

string[] texts = [
    "Where is my order?",
    "Can I track my shipment?",
    "How do I return a defective product?",
    "What are your customer service opening hours?",
    "Onde está meu pedido?"
];
var embeddings = await generator.GenerateAsync(texts);
var question = embeddings[0].Vector;
Console.WriteLine($"Dimensions: {question.Length}");
for (int i = 0; i < texts.Length; i++)
{
    float score = TensorPrimitives.CosineSimilarity(question.Span, embeddings[i].Vector.Span);
    Console.WriteLine($"{score:F4}  {texts[i]}");
}
```

O `OllamaApiClient` implementa `IEmbeddingGenerator<string, Embedding<float>>`. Com um deployment de embeddings no [Foundry](https://learn.microsoft.com/en-us/azure/ai-foundry/openai/how-to/embeddings), o [exemplo .NET](https://learn.microsoft.com/en-us/dotnet/ai/vector-stores/how-to/build-vector-search-app) usa `AsIEmbeddingGenerator()` sobre o cliente de embeddings.

### Aula 06.2 · Vector Store e Semantic Search

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter VectorStoreTests`. Em [VectorStoreTests.cs](tests/Northwind.Infrastructure.Tests/VectorStoreTests.cs), o conector [CommunityToolkit.VectorData.InMemory](https://www.nuget.org/packages/CommunityToolkit.VectorData.InMemory/1.0.0) armazena os registros durante a execução. Só o gerador é simulado.

1. Em `GeneratesEmbeddingsForRecordAndQuery`, inspecione `generator.Inputs`. A chave identifica o registro, `Content` preserva o texto e `Embedding` fornece o texto para [geração automática](https://learn.microsoft.com/en-us/dotnet/ai/vector-stores/embedding-generation). O conector gera um vetor ao gravar e outro ao enumerar a busca.
2. Em `RanksByCosineSimilarityAndAppliesLimits`, os vetores simulados têm duas dimensões. A similaridade de cosseno ordena entrega (1), rastreamento (0,8) e devolução (0). Com `top: 2` aparecem os dois primeiros. Com `top: 3` e `ScoreThreshold = 0.85`, só entrega passa. O limite é um máximo e a busca pode retornar zero resultados.
3. Em `StoresUpdatesAndDeletesByKey`, observe que gravar uma nova frase com o mesmo ID substitui o conteúdo e altera o resultado da busca. A exclusão remove o registro.

**Experiência com Ollama real.** Salve o exemplo em `bin/Search06.cs` na raiz de Northwind e execute `dotnet run --file bin/Search06.cs -c Release` com o SDK .NET 10. Ajuste o endereço do Ollama local se necessário. As frases são fictícias. O modelo usa 1.024 dimensões.

```csharp
#:property PublishAot=false
#:project ../src/Northwind.Infrastructure/Northwind.Infrastructure.csproj
#:package CommunityToolkit.VectorData.InMemory
using CommunityToolkit.VectorData.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using OllamaSharp;

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), "qwen3-embedding:0.6b");
using var store = new InMemoryVectorStore(new() { EmbeddingGenerator = generator });
using var policies = store.GetCollection<int, PolicyRecord>("policies");
await policies.EnsureCollectionExistsAsync();
await policies.UpsertAsync([
    new PolicyRecord { Id = 1, Content = "Orders arrive within five business days." },
    new PolicyRecord { Id = 2, Content = "Return products within 30 days." },
    new PolicyRecord { Id = 3, Content = "Customers can cancel pending orders." },
    new PolicyRecord { Id = 4, Content = "Customer service is open from 9 am to 5 pm." }
]);

string[] questions = ["Can I cancel my order?", "Posso devolver um produto?",
    "When will my purchase arrive?", "Qual é o horário de atendimento?", "What is the capital of Ireland?"];
foreach (double? threshold in new double?[] { null, 0.70, 0.55 })
{
    Console.WriteLine($"ScoreThreshold = {threshold?.ToString() ?? "sem filtro"}");
    foreach (var question in questions)
    {
        Console.WriteLine(question);
        await foreach (var hit in policies.SearchAsync(question, top: 2,
            options: new() { ScoreThreshold = threshold }))
            Console.WriteLine($"{hit.Score:F4}  {hit.Record.Content}");
    }
}

public sealed class PolicyRecord
{
    [VectorStoreKey]
    public int Id { get; set; }
    [VectorStoreData]
    public required string Content { get; set; }
    [VectorStoreVector(1024, DistanceFunction = DistanceFunction.CosineSimilarity)]
    public string Embedding => Content;
}
```

Com `top: 2` sem filtro, a pergunta sobre a Irlanda retornou entrega (0,3124) e devolução (0,3114). O limite 0,70 descartou tudo, inclusive cancelamento (0,6902). Com 0,55, a pergunta sobre a Irlanda ficou sem resultados e as quatro perguntas de negócio mantiveram a política esperada entre os dois primeiros resultados.

Para “Posso devolver um produto?”, cancelamento (0,6341) ficou à frente de devolução (0,6187). Com `top: 1` perderíamos a política correta. O limiar filtra os resultados sem alterar a ordem. O valor 0,55 vale como experimento com estas frases e este modelo.

### Aula 06.3 · Document Ingestion

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter PolicyIngestionTests`. Em [PolicyReader.cs](src/Northwind.Infrastructure/AI/Knowledge/PolicyReader.cs), acompanhe `ReadAsync` com um dos arquivos fictícios de [Knowledge/Policies](Knowledge/Policies). O exercício usa [Microsoft.Extensions.DataIngestion](https://learn.microsoft.com/en-us/dotnet/ai/conceptual/medi-library) em preview.

1. O `MarkdownReader` lê o arquivo. O nome identifica o documento dentro da pasta, por isso cada nome deve ser único.
2. O `HeaderChunker` mantém o título e a seção no trecho. O limite é de 128 tokens medidos por `o200k_base`, uma referência de tamanho independente do tokenizador do Qwen. Como as seções são curtas e independentes, usamos zero tokens de sobreposição. Uma sobreposição positiva repetiria parte do texto entre cortes de trechos longos.
3. No exercício em memória, o `VectorStoreWriter<string>` grava os trechos com geração automática de embeddings. Inspecione `hit.Record` para ver a origem (`documentid`), os títulos (`context`) e o texto (`content`). Entrega, cancelamento e atendimento produziram dois registros cada. Devoluções produziu três.
4. Com `IncrementalIngestion`, reprocessar o mesmo nome substitui os trechos daquele arquivo, inclusive quando uma seção desaparece. Um arquivo vazio é rejeitado. Remover ou renomear um arquivo no disco exige recriar a coleção ou excluir a origem antiga. O exercício começa com uma coleção em memória vazia a cada execução.

#### Experiência manual com Ollama

Na raiz de Northwind, salve o código em `bin/Ingest06.cs` e execute `dotnet run --file bin/Ingest06.cs -c Release` com o SDK .NET 10. Ajuste o endereço do Ollama local se necessário. A busca pede até dez resultados para permitir a inspeção dos nove registros.

```csharp
#:property PublishAot=false
#:project ../src/Northwind.Infrastructure/Northwind.Infrastructure.csproj
#:package CommunityToolkit.VectorData.InMemory
using CommunityToolkit.VectorData.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DataIngestion;
using Microsoft.Extensions.VectorData;
using Microsoft.ML.Tokenizers;
using OllamaSharp;

using IEmbeddingGenerator<string, Embedding<float>> generator =
    new OllamaApiClient(new Uri("http://localhost:11434"), "qwen3-embedding:0.6b");
using var store = new InMemoryVectorStore(new() { EmbeddingGenerator = generator });
var reader = new MarkdownReader();
var chunker = new HeaderChunker(new(TiktokenTokenizer.CreateForEncoding("o200k_base"))
{
    MaxTokensPerChunk = 128,
    OverlapTokens = 0
});
using var writer = new VectorStoreWriter<string>(store, 1024, new()
{
    CollectionName = "policies",
    DistanceFunction = DistanceFunction.CosineSimilarity,
    IncrementalIngestion = true
});
var folder = new DirectoryInfo("Knowledge/Policies");
foreach (var file in folder.EnumerateFiles("*.md"))
{
    var document = await reader.ReadAsync(file, file.Name, "text/markdown", CancellationToken.None);
    await writer.WriteAsync(chunker.ProcessAsync(document));
}

var hits = writer.VectorStoreCollection.SearchAsync("Quanto tempo demora meu reembolso?", top: 10);
await foreach (var hit in hits)
{
    Console.WriteLine($"{hit.Score:F4} | {hit.Record["documentid"]} | {hit.Record["context"]}");
    Console.WriteLine(hit.Record["content"]);
}
```

Para “Quanto tempo demora meu reembolso?”, o primeiro resultado foi `returns.md` → `Refund processing` (0,5126), seguido de `Return period` (0,4242). O limiar 0,55 do exercício anterior teria excluído a seção correta. Ao mudar os documentos ou a divisão dos trechos, reavalie o limiar com perguntas representativas.

### Aula 06.3.1 · Persistência vetorial no SQL Server

O serviço padrão `sql` do [Compose](docker-compose.yml) usa [SQL Server 2025 Developer](https://learn.microsoft.com/en-us/sql/sql-server/ai/vectors). No SSMS, conecte-se a `127.0.0.1,1435` e selecione `Northwind`. Aplique as migrations antes de consultar `dbo.Orders`. O schema `knowledge` está reservado aos documentos e vetores.

A migration `AddDocumentChunks` cria `knowledge.DocumentChunks` no SQL Server. [PolicyIngestion](src/Northwind.Infrastructure/AI/Knowledge/PolicyIngestion.cs) usa o `PolicyReader` da 06.3. O método `IndexAsync` gera e valida os vetores antes de substituir os registros de cada arquivo em uma transação. A chave combina nome do arquivo e posição. O [EF Core 10](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/vector-search) traduz a ordenação por distância de cosseno em `VECTOR_DISTANCE`. Para comparar com a similaridade da 06.3, a projeção calcula `1 - distância`.

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter PolicyIngestionTests` para verificar a preparação dos registros e a tradução SQL sem servidor. No teste manual com SQL Server real e gerador simulado, a reindexação preservou nove trechos. Os registros de teste foram removidos.

#### Como indexar as políticas com Ollama

O comando [tools/SqlPolicies.cs](tools/SqlPolicies.cs) acompanha o projeto. Use o SDK .NET 10 na raiz de Northwind. Para conferir quais arquivos serão enviados ao Ollama, execute primeiro:

```powershell
dotnet run --file tools/SqlPolicies.cs -- --list
```

Para indexar e pesquisar, prepare o [SQL Server 2025](#sql-server-2025-for-a-fresh-environment) e aplique as migrations até `AddDocumentChunks` no banco de laboratório. Mantenha `ConnectionStrings__Northwind` definida no mesmo terminal. A ferramenta não lê o `.env` do Compose nem os User Secrets da API. Ela não inicia a API nem aplica migrations.

O Ollama usa `http://localhost:11434` por padrão. Verifique com `ollama list` se o servidor tem `qwen3-embedding:0.6b`. Para instalar o modelo em uma máquina nova, execute `ollama pull qwen3-embedding:0.6b` nela. Para usar outro servidor, defina `AI__Ollama__Endpoint` com a URL do Ollama antes de executar os comandos.

```powershell
dotnet run --file tools/SqlPolicies.cs -- --index
dotnet run --file tools/SqlPolicies.cs -- --search "Quanto tempo demora meu reembolso?"
```

Para cadastrar uma política, adicione um arquivo Markdown com seções em [Knowledge/Policies](Knowledge/Policies) e repita `--index`. O comando reprocessa todos os arquivos `.md` diretamente nessa pasta. Cada arquivo substitui os trechos de mesmo nome em uma transação. Se uma etapa falhar, as gravações anteriores continuam válidas. Arquivos removidos ou renomeados não são excluídos automaticamente do banco. A busca gera apenas o vetor da pergunta e mostra até três resultados.

Com o `qwen3-embedding:0.6b`, a consulta sobre reembolso retornou Refund processing (0,5126), Return period (0,4242) e Support requests (0,4010). A ordem e as pontuações a quatro casas decimais coincidiram com a busca em memória e se repetiram em outro processo sem reindexar os documentos.

Para inspecionar os registros no SSMS, converta o vetor em texto.

```sql
USE [Northwind];
GO
SELECT DocumentId, Position, Context, Content, CAST(Embedding AS varchar(max)) AS Embedding
FROM knowledge.DocumentChunks
ORDER BY DocumentId, Position;
```

Use `docker compose stop sql` para parar o serviço sem remover o volume.

### Aula 06.4 · RAG integrado ao Agent Framework

O [exemplo .NET de RAG](https://learn.microsoft.com/en-us/agent-framework/agents/rag) mostra como registrar um `AIContextProvider`. O [SupportAgentFactory](src/Northwind.Infrastructure/AI/Agents/SupportAgentFactory.cs) usa `TextSearchProvider` com `BeforeAIInvoke`. A busca ocorre antes da resposta, inclusive para perguntas operacionais. Uma chamada de ferramenta dentro da execução não exige uma nova busca.

Em [PolicyContext](src/Northwind.Infrastructure/AI/Knowledge/PolicyContext.cs), acompanhe a conversão de `PolicyMatch` em `TextSearchResult`. Para ambos os provedores de chat, a pergunta passa pelo Ollama configurado com `qwen3-embedding:0.6b`. O SQL Server retorna até três trechos de `knowledge.DocumentChunks`. A consulta só lê o índice existente. Em caso de indisponibilidade de rede ou SQL, o agente pode continuar com as ferramentas de pedidos.

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~GroundsOrderQuestion`. No [teste](tests/Northwind.Infrastructure.Tests/AgentTests.cs), inspecione `messages` no cliente simulado para “Can I cancel order 10248?”. Compare o trecho de `cancellation.md` com o resultado de `GetOrderStatus`. O documento explica a regra e a ferramenta consulta o estado do pedido. Cancelar continua exigindo aprovação.

As instruções pedem arquivo e seção na resposta textual ou em `Message` no modo estruturado. O modelo deve reconhecer quando faltam evidências. As citações são geradas pelo modelo e não têm validação automática. O teste verifica o contexto e o fluxo de ferramentas. A correção da resposta real depende do modelo.

#### Validação com Ollama e SQL Server

Mantivemos três trechos sem corte fixo. A pergunta “Qual é a política de devolução?” recuperou Return period com 0,4506. Já “Does Northwind accept Bitcoin?” encontrou Refund processing com 0,4632, embora o trecho não responda à pergunta. O modelo reconheceu que não podia confirmar a aceitação de Bitcoin.

Após o ajuste das [instruções](src/Northwind.Infrastructure/AI/Instructions/CustomerSupportInstructions.cs), repetimos cinco consultas em sessões independentes com o `qwen3.5:2b`. Cada uma usou `GetOrderStatus` uma vez e duas chamadas de chat. O agente informou que o 10249 já estava cancelado sem atribuir autoria e respondeu ao status do 10248 sem inferir localização. Nenhuma execução chamou `CancelOrder`.

Nas perguntas de cancelamento, o agente distinguiu o pedido enviado 10248 do pendente 10251, mas omitiu as referências nos dois casos e a necessidade de confirmação no segundo. Para o 999999, identificou a ausência do pedido e acrescentou uma política desnecessária com a palavra literal `section` na citação. Estes resultados descrevem uma rodada e dependem do estado dos pedidos.

#### Histórico do chat e memória da pesquisa

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter PolicySearchMemoryIsSeparateFromChatHistory`. Em [SessionTests.cs](tests/Northwind.Infrastructure.Tests/SessionTests.cs), compare `queries[1]` (sessão independente) e `queries[2]` (continuação). Inspecione também `messages` no cliente simulado. Na continuação, o chat recebe a pergunta e a resposta anteriores mesmo quando a busca usa apenas a pergunta atual.

No [TextSearchProvider](https://github.com/microsoft/agent-framework/blob/main/dotnet/src/Microsoft.Agents.AI/TextSearchProvider.cs) da versão 1.19.0, `RecentMessageMemoryLimit` vale 0 por padrão. Com limite 1 e papéis padrão, a pergunta anterior entra na pesquisa. Ao incluir explicitamente `User` e `Assistant` em `RecentMessageRolesIncluded`, o limite 1 inclui a última resposta e o limite 2 inclui ambas as mensagens. A pergunta atual entra em todos os casos.

Com Ollama real e limite 0, “And what if it has already shipped?” recebeu a regra correta de cancelamento tanto isoladamente quanto após “What is your cancellation policy?”. A resposta isolada omitiu a referência. Na continuação, o modelo citou `delivery.md` · Missing shipments para devoluções, embora essa seção trate de encomendas não recebidas. A seção relevante é `cancellation.md` · Shipped orders.

#### Pesquisa contextual com Ollama e SQL Server

Comparamos “How long do I have?” em duas sessões com o provider nativo e `InMemoryChatHistoryProvider`, sem ferramentas de pedidos. A primeira resposta simulada foi “What would you like to know?”. Após timeouts na geração padrão, repetimos os quatro casos com o Qwen real no segundo turno, solicitando `think=false`, temperatura 0 e até 240 tokens. Essas opções ficaram restritas ao experimento.

| Mensagem anterior | Limite | 1º trecho | 2º trecho | 3º trecho |
|---|---:|---|---|---|
| Qualquer uma das duas | 0 | Support requests (0,4512) | Missing shipments (0,4160) | Pending orders (0,4087) |
| What is your return policy? | 1 | Return period (0,5803) | Damaged products (0,5285) | Refund processing (0,4774) |
| I received a damaged product. | 1 | Damaged products (0,6160) | Return period (0,4437) | Missing shipments (0,4297) |

O modelo acertou 30 dias corridos e 48 horas nos dois limites. Ao inspecionar as mensagens do segundo turno, confirmamos que o primeiro bloco de contexto continuava no histórico com o prazo relevante. Com limite 0, a nova busca perdeu os dois prazos e a resposta sobre danos citou incorretamente `customer-service.md`. Com limite 1, as duas respostas citaram as seções corretas de `returns.md`.

O [PolicyContext](src/Northwind.Infrastructure/AI/Knowledge/PolicyContext.cs) agora usa `RecentMessageMemoryLimit = 1` para incluir a última mensagem do usuário na pesquisa. Ao retomar uma aprovação, o agente usa a mesma sessão sem o provider de pesquisa para evitar repetir a consulta anterior.

**Revisão opcional da 06.4** · Repetir os testes no Postman com o limite 1, usando uma sessão nova por cenário. Comparar a continuidade da conversa e a mudança de assunto, por exemplo de devolução para horário de atendimento.

### Aula 07.1.1 · Multiple e Sequential Tool Calls

Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~CorrelatesOrderStatusesByCallId`. Em [AgentTests.cs](tests/Northwind.Infrastructure.Tests/AgentTests.cs), o cliente simulado decide quando pedir cada consulta. O agente real executa `GetOrderStatus` duas vezes em um único `RunAsync`.

| `requestTogether` | O que o cliente recebe na segunda interação | Total de chamadas ao cliente |
|---|---|---|
| `true` | Os dois resultados. Já pode responder. | 2 |
| `false` | Apenas o resultado de 10248. Ainda precisa solicitar 10249. | 3 |

Pare em `if (modelCalls == 1)` quando `modelCalls == 2` e inspecione `results`. Cada `FunctionResultContent` mantém o `CallId` do respectivo `FunctionCallContent`. Ao final, `call1` corresponde a 10248 (Shipped) e `call2` a 10249 (Pending). A correlação independe da posição dos resultados. Pedir duas consultas juntas não implica execução paralela.

### Aula 07.1.2 · Tool Choice e controle de execução

Em [AgentTests.cs](tests/Northwind.Infrastructure.Tests/AgentTests.cs), passe `ChatClientAgentRunOptions` a `RunAsync` e inspecione `options` dentro do `ScriptedClient`. O modo padrão (`null`) equivale a `Auto`.

- `DisablesToolChoiceForOneRunOnly` pede uma resposta sem ferramentas com `None`. Na próxima execução da mesma sessão, o agente volta a `Auto`.
- `RequiresAToolInitiallyAndAllowsSequentialLookups` usa `RequireAny` para exigir uma ferramenta à escolha do modelo. Depois do primeiro resultado, o modo volta a `Auto`. O cliente simulado pede outra consulta e então responde.

Nas três interações do segundo teste, [AllowMultipleToolCalls](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.ai.chatoptions.allowmultipletoolcalls) permanece em `false`. A opção pede ao provedor no máximo uma chamada por resposta. O total de consultas no turno pode ser maior. A execução concorrente é uma decisão separada, controlada por `FunctionInvokingChatClient.AllowConcurrentInvocation`.

Os testes verificam as opções que chegam ao cliente. O suporte de cada provedor a [ChatToolMode](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.ai.chattoolmode) precisa de validação real. A aprovação humana para cancelar pedidos continua independente da escolha da ferramenta.

### Aula 07.1.3 · Limites e tratamento de falhas

Em [AgentTests.cs](tests/Northwind.Infrastructure.Tests/AgentTests.cs), compare os dois casos de `DistinguishesMissingOrderFromToolFailure`. Pare depois de `Assert.Single` e examine o mesmo `CallId` nos dois cenários.

| Cenário | `result.Result` | `result.Exception` |
|---|---|---|
| Pedido inexistente | `Order not found` | `null` |
| Falha simulada de leitura | Mensagem genérica, sem o diagnóstico privado | `InvalidOperationException` |

Com `IncludeDetailedErrors` no padrão `false`, a exceção continua acessível localmente. O teste verifica o texto do resultado que chega ao cliente simulado. Após a falha, o cliente pode responder sem repetir a consulta.

Os dois testes seguintes configuram o [FunctionInvokingChatClient](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.ai.functioninvokingchatclient) obtido por `agent.GetService<FunctionInvokingChatClient>()` antes de executar o agente de teste.

- `LimitsRepeatedStatusRequests` solicita o mesmo status enquanto houver ferramentas disponíveis. Com `MaximumIterationsPerRequest = 2` na versão 10.11.1, observe duas consultas e uma terceira interação sem ferramentas para concluir a resposta. Cada rodada pode conter mais de uma chamada de ferramenta, como na 07.1.1.
- `StopsImmediatelyWhenNoToolErrorsAreAllowed` define `MaximumConsecutiveErrorsPerRequest = 0`. A primeira exceção de leitura chega ao chamador de `RunAsync` após uma única tentativa.

Os limites são locais aos testes. A configuração de produção permanece inalterada.

### Aula 07.2 · MCP Fundamentals

Hoje, o `SupportAgentFactory` registra `OrderTools.GetOrderStatusAsync` com `AIFunctionFactory.Create`. O Function Calling permite ao modelo solicitar a consulta. O [Model Context Protocol](https://modelcontextprotocol.io/docs/learn/architecture) padroniza como uma aplicação descobre e usa capacidades de outro processo.

```text
Atual     SupportAgent → OrderTools → OrderService
07.4      McpOrderStatusAgent → MCP Client → Northwind.McpServer
07.5      Northwind.McpServer → HttpClient → Northwind.Api → OrdersController → OrderService
```

Para o pedido 10248, compare a descoberta (`tools/list`, nome, descrição e esquema de entrada) com a execução (`tools/call`, nome e argumentos). O Host escolhe quais ferramentas oferecer ao modelo. No [exemplo .NET do Agent Framework](https://learn.microsoft.com/en-us/agent-framework/agents/tools/local-mcp-tools), o cliente do [SDK oficial C#](https://github.com/modelcontextprotocol/csharp-sdk) usa `ListToolsAsync()` para obter ferramentas compatíveis com `AITool`.

Uma Tool consulta o status. Um Resource pode disponibilizar uma política por URI. Um Prompt pode oferecer um modelo de mensagem de atendimento. O transporte `stdio` usa a entrada e a saída padrão de um processo filho. Streamable HTTP permite acessar um servidor independente por HTTP.

**Exercício de revisão.** Em que momento o pedido 10248 é consultado? Qual camada decide o status? Por que descobrir uma ferramenta de cancelamento não concede autorização para executá-la?

**Decisão arquitetural.** O `Northwind.McpServer` será um serviço ASP.NET Core independente da `Northwind.Api`, com endpoint `/mcp` via Streamable HTTP. Assim, vários consumidores poderão compartilhar o servidor e ele poderá ser implantado separadamente.

### Aula 07.3.1 · Projeto ASP.NET Core e SDK MCP

O [Northwind.McpServer](src/Northwind.McpServer/Northwind.McpServer.csproj) herda `net10.0` de `Directory.Build.props`. A versão do [SDK MCP para ASP.NET Core](https://www.nuget.org/packages/ModelContextProtocol.AspNetCore/2.5.0) fica em `Directory.Packages.props`. O projeto não referencia as camadas internas do Northwind.

### Aula 07.3.2 · Streamable HTTP

No [Program.cs](src/Northwind.McpServer/Program.cs), `AddMcpServer()` registra os serviços MCP e `WithHttpTransport()` configura o transporte HTTP antes de `Build()`. Depois, `MapMcp("/mcp")` associa a rota ao protocolo. O padrão do SDK 2.5.0 é stateless. O servidor não mantém estado de transporte entre requisições. As sessões do SupportAgent continuam independentes.

Após o build, execute na pasta Northwind e mantenha o servidor restrito à máquina local enquanto não houver autenticação.

```powershell
dotnet run --project src/Northwind.McpServer --no-build
```

Em outro PowerShell, simule um cliente da revisão `2025-11-25` com uma mensagem de inicialização. Abrir a URL no navegador envia um GET e não executa esta operação.

```powershell
'{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"northwind-check","version":"1.0"}}}' |
    curl.exe --max-time 6 -i -sS -H 'Content-Type: application/json' -H 'Accept: application/json, text/event-stream' --data-binary '@-' http://127.0.0.1:5090/mcp
```

Confira HTTP 200 e, no evento `message`, o mesmo `id` 1 e `result.serverInfo.name` igual a `Northwind.McpServer`. Na 07.3.2, `capabilities` anuncia apenas `logging`. Encerre com Ctrl+C no primeiro terminal.

### Aula 07.3.3 · Primeira ferramenta MCP

Em [OrderTools.cs](src/Northwind.McpServer/Tools/OrderTools.cs), `[McpServerToolType]` identifica a classe de ferramentas e `[McpServerTool]` expõe o método. O registro explícito `.WithTools<OrderTools>()` segue o [exemplo oficial em C#](https://github.com/modelcontextprotocol/csharp-sdk/blob/main/samples/AspNetCoreMcpServer/Program.cs). O SDK usa `Description` e a assinatura para descrever a operação e gerar o esquema de entrada. `ReadOnly = true` informa ao cliente que a consulta é de leitura.

#### Como testar com o MCP Inspector

Desde a 07.5.2, executar a ferramenta exige a Northwind.Api e consulta o banco. Para repetir os cenários sem banco, use os testes da 07.5.2. A descoberta das ferramentas continua funcionando apenas com o servidor MCP.

Se a versão anterior do servidor ainda estiver em execução, pare-a com Ctrl+C. Na pasta Northwind, inicie o servidor com a ferramenta registrada.

```powershell
dotnet run --project src/Northwind.McpServer
```

Em outro terminal, com Node.js e npm instalados, inicie o [MCP Inspector](https://github.com/modelcontextprotocol/inspector).

```powershell
npx -y @modelcontextprotocol/inspector
```

1. Abra a URL completa exibida pelo Inspector no terminal. Mantenha os dois processos em execução.
2. Selecione **Streamable HTTP**, informe `http://127.0.0.1:5090/mcp` e clique em **Connect**.
3. Em **Tools**, clique em **List Tools** se necessário. A lista deve conter apenas `GetOrderStatus`.
4. Selecione a ferramenta, preencha o campo inteiro obrigatório `orderId` e clique em **Run Tool**. Teste com 10248 e depois com 99999.

**Validação manual da 07.3.3 no Inspector e no Postman.** Na simulação original, o pedido 10248 retornou `Shipped` e o 99999 retornou `Order not found`.

### Aula 07.3.4 · Testes de descoberta e execução

Em [OrderToolTests.cs](tests/Northwind.McpServer.Tests/OrderToolTests.cs), `WebApplicationFactory<Program>` inicia o servidor em memória. O `HttpClient` criado pela fábrica leva as mensagens do `McpClient` oficial até `/mcp` via `HttpClientTransport`. Não é preciso iniciar o Inspector ou ocupar uma porta. Na pasta Northwind, execute `dotnet test tests/Northwind.McpServer.Tests`.

- `ListToolsAsync()` confirma que apenas `GetOrderStatus` está disponível, com indicação de leitura e `orderId` inteiro obrigatório.
- `CallToolAsync()` devolve `Shipped` para 10248 e `Order not found` para 99999. Ambos são resultados de negócio válidos.
- Uma ferramenta desconhecida gera `McpProtocolException` com `InvalidParams`. Omitir `orderId` na ferramenta conhecida devolve um resultado com `IsError` verdadeiro.

### Aula 07.4 · MCP Client no Agent Framework

O [McpOrderInquiry](src/Northwind.Infrastructure/AI/Agents/McpOrderInquiry.cs) abre um cliente por pergunta e reutiliza o transporte HTTP subjacente via `HttpClient`. A configuração `AI:Mcp:Endpoint` aponta para `http://127.0.0.1:5090/mcp`. O cliente [ModelContextProtocol.Core 2.4.1](https://www.nuget.org/packages/ModelContextProtocol.Core/2.4.1) mantém Microsoft.Extensions.AI.Abstractions 10.11.1 no agente. O servidor independente usa o SDK 2.5.0.

Como no [exemplo .NET](https://learn.microsoft.com/en-us/agent-framework/agents/tools/local-mcp-tools), `ListToolsAsync()` devolve ferramentas compatíveis com `AITool`. A fábrica recebe somente `GetOrderStatus`. O cliente permanece aberto até o fim de `RunAsync`, quando o framework já processou as chamadas solicitadas pelo modelo. Falhas de conexão na descoberta ou ausência da ferramenta retornam HTTP 503 sem recorrer às funções locais.

Para comparar os fluxos, inicie o servidor MCP e a API com `Database__ApplyMigrations=false`. Com Ollama disponível, envie a pergunta do pedido 10248 para `POST /api/support/mcp/ollama/ask` em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http). Reutilize o `sessionId` apenas na mesma rota. O agente MCP consulta apenas o status, sem RAG ou cancelamento. O fluxo local mantém suas ferramentas, políticas e aprovações.

Para validar sem modelos, banco ou portas externas, execute `dotnet test tests/Northwind.Api.Tests --filter FullyQualifiedName~McpSupportTests`. Os [testes](tests/Northwind.Api.Tests/McpSupportTests.cs) simulam o chat e as respostas HTTP do MCP, verificam a chamada, o isolamento das sessões e os casos de indisponibilidade.

#### MCP com Foundry

Use `POST /api/support/mcp/foundry/ask` com o mesmo corpo da rota MCP do Ollama. O exemplo em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http) consulta o pedido 10250. Essa rota usa a configuração `AI:Foundry` existente e envia a pergunta e os resultados das ferramentas ao Azure. Use apenas dados fictícios autorizados.

Os dois provedores reutilizam [McpOrderInquiry](src/Northwind.Infrastructure/AI/Agents/McpOrderInquiry.cs) e oferecem apenas `GetOrderStatus`. Cada rota mantém seu próprio histórico. Um `sessionId` de outra rota retorna HTTP 404. Os testes de `McpSupportTests` substituem ambos os clientes de chat e o transporte HTTP do MCP. Na validação manual com Foundry, o trace do Aspire mostrou duas chamadas ao modelo, com a execução de `GetOrderStatus` entre elas.

### Aula 07.5.1 · Cliente HTTP tipado no servidor MCP

O [Program.cs](src/Northwind.McpServer/Program.cs) registra `AddHttpClient<NorthwindApiClient>()`. A [IHttpClientFactory](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory) fornece o cliente configurado ao [NorthwindApiClient](src/Northwind.McpServer/Clients/NorthwindApiClient.cs), que envia `GET api/orders/{orderId}` e lê apenas o campo `status` do JSON.

Os endereços têm funções distintas. Na API, `AI:Mcp:Endpoint` aponta para o servidor MCP na porta 5090. No servidor MCP, `NorthwindApi:BaseAddress` aponta para a REST API em `http://localhost:5080/`. Para alterar a base, defina `NorthwindApi__BaseAddress` no processo do servidor MCP e inclua a barra final.

Execute `dotnet test tests/Northwind.McpServer.Tests --filter FullyQualifiedName~NorthwindApiClientTests`. O [teste](tests/Northwind.McpServer.Tests/NorthwindApiClientTests.cs) verifica a configuração, o método GET, a URL e a leitura de `Pending` para um pedido fictício. O handler simulado evita chamadas de rede.

### Aula 07.5.2 · GetOrderStatus via REST

O SDK cria [OrderTools](src/Northwind.McpServer/Tools/OrderTools.cs) com o cliente tipado a cada chamada. O método C# agora é assíncrono. O nome público continua `GetOrderStatus` e o único argumento continua `orderId`. O SDK fornece o `CancellationToken`, que acompanha a consulta HTTP. Para preservar o contrato, o cliente traduz HTTP 404 em `null` e a ferramenta devolve `Order not found`.

Execute `dotnet test tests/Northwind.McpServer.Tests --filter FullyQualifiedName~OrderToolTests`. Depure `ReturnsBusinessResult` e acompanhe `GetOrderStatusAsync` na ferramenta e no cliente. O HTTP simulado devolve `Shipped` para 10248, `Pending` para 10249 e HTTP 404 para 99999. Esses valores pertencem aos testes.

Na validação manual com Ollama, o pedido 10250 retornou `Shipped` na REST API, na ferramenta MCP e na resposta do agente. Após alterar o código, pare o servidor anterior com Ctrl+C antes de recompilar. Uma instância antiga pode continuar servindo dados simulados ou bloquear o executável no Windows (MSB3026).

### Aula 07.5.3 · Falhas HTTP e resultados de negócio

O [cliente REST](src/Northwind.McpServer/Clients/NorthwindApiClient.cs) reconhece os estados do contrato Northwind. A [ferramenta](src/Northwind.McpServer/Tools/OrderTools.cs) traduz as falhas esperadas em `McpException` com uma mensagem segura. O SDK inclui o nome da ferramenta e devolve `CallToolResult.IsError` verdadeiro ao cliente MCP. O cancelamento solicitado pelo chamador continua a ser propagado.

| Resposta ou falha da REST API | Resultado de GetOrderStatus | IsError |
|---|---|---|
| HTTP 200 com status válido | Pending, Shipped ou Cancelled | Não |
| HTTP 404 | Order not found | Não |
| HTTP 500 ou falha de conexão | The order service is unavailable. | Sim |
| Tempo limite excedido | The order status request timed out. | Sim |
| JSON inválido, status ausente ou desconhecido | The order service returned an invalid response. | Sim |

Execute `dotnet test tests/Northwind.McpServer.Tests --filter FullyQualifiedName~OrderToolTests`. Compare `ReturnsBusinessResult` com `ReturnsSafeToolErrorForApiFailure` em [OrderToolTests.cs](tests/Northwind.McpServer.Tests/OrderToolTests.cs). Os números de pedido usados para provocar falhas existem apenas no handler de teste. Os resultados da tabela descrevem o protocolo MCP. A resposta final do modelo pode variar.

Para reproduzir uma falha de conexão, mantenha apenas o servidor MCP em execução com o perfil de desenvolvimento e chame `GetOrderStatus` pelo Inspector. Verifique `isError: true` e a mensagem `The order service is unavailable.`. O erro JSON-RPC `-32603` indica outra falha. Se o console mostrar `Cannot open log for source '.NET Runtime'`, confira o ambiente. O [perfil Development](src/Northwind.McpServer/appsettings.Development.json) desativa apenas a gravação no Event Log do Windows para evitar que uma falha de permissão oculte o erro da ferramenta. Os logs de console continuam ativos.

**Validação manual no Inspector.** Com a API da porta 5080 desligada e o MCP ativo na 5090, a descoberta continuou disponível. Ao executar a ferramenta, o Inspector exibiu `An error occurred invoking 'GetOrderStatus': The order service is unavailable.` A resposta MCP continha `isError: true`. Para comparar com o caso de pedido inexistente, reinicie a API com `Database__ApplyMigrations=false` e consulte um ID ausente. O resultado esperado é `Order not found` sem erro da ferramenta.

**Melhoria futura · 07.5.4.** Complementar a cobertura do cliente HTTP com cenários de cancelamento e respostas incompletas.

### Aula 08.1 · Fundamentos de Workflows

Um workflow descreve um processo. Cada execução recebe uma entrada concreta. No [exemplo em C# da Microsoft](https://learn.microsoft.com/en-us/agent-framework/concepts/workflows/builder-and-execution), o grafo conecta várias etapas. Para observar quando a consulta acontece, usamos uma única etapa, sem modelo de IA ou servidor HTTP.

1. Em [OrderStatusWorkflow.cs](src/Northwind.Infrastructure/AI/Workflows/OrderStatusWorkflow.cs), `BindAsExecutor` adapta a função de consulta. O mesmo passo inicia o fluxo e fornece sua saída por meio de `WithOutputFrom`. O método `Build()` monta o grafo.
2. Em [OrderStatusWorkflowTests.cs](tests/Northwind.Infrastructure.Tests/OrderStatusWorkflowTests.cs), pare antes de `RunAsync`. Confira que `repository.Reads` vale zero. Avance sobre a chamada e confira que vale um.
3. Examine `output.Data` no evento `WorkflowOutputEvent`. O repositório de teste retorna dados de exemplo para 10248 (`Shipped`) e 10249 (`Pending`). Para 99999, o fluxo produz `Order not found`.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~OrderStatusWorkflowTests
```

Para consultar apenas o status na aplicação, a chamada direta ao `OrderService` continua mais simples. O grafo passa a ser útil quando precisamos coordenar etapas e controlar como os dados circulam entre elas.

### Aula 08.2 · Executors e Edges

Em [OrderDetailsWorkflow.cs](src/Northwind.Infrastructure/AI/Workflows/OrderDetailsWorkflow.cs), cada Executor tem uma responsabilidade. O primeiro consulta o pedido e o segundo formata a resposta. A [Edge do exemplo em C#](https://learn.microsoft.com/en-us/agent-framework/concepts/workflows/builder-and-execution) conecta a saída de uma etapa à entrada da próxima.

```text
int → GetOrder → OrderLookup → FormatOrder → string
```

`AddEdge(lookup, format)` encaminha a mensagem entre as etapas. `WithOutputFrom(format)` publica apenas a resposta formatada. A mensagem `OrderLookup` preserva o ID consultado mesmo quando o serviço devolve um `OrderDetailsDto` nulo.

Execute os [testes da aula](tests/Northwind.Infrastructure.Tests/OrderDetailsWorkflowTests.cs) com pontos de interrupção no retorno de `GetOrderAsync` e na entrada de `FormatOrder`. Compare `details` com `result.Details` para 10248 e 99999. Confira que os dois casos fazem uma leitura e produzem uma única saída.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~OrderDetailsWorkflowTests
```

### Aula 08.3 · Sequential Workflows

“Meu pedido já foi entregue?” O [fluxo de atendimento](src/Northwind.Infrastructure/AI/Workflows/DeliverySupportWorkflow.cs) segue a [política de entrega](Knowledge/Policies/delivery.md). O envio não confirma a entrega e a data solicitada não é uma garantia.

```text
int → GetOrder → OrderLookup → PrepareDelivery → DeliveryFacts → Reply → string
```

O fluxo da 08.2 já era sequencial. Aqui, duas chamadas a `AddEdge` definem três etapas dependentes, como no [exemplo em C# da Microsoft](https://learn.microsoft.com/en-us/agent-framework/concepts/workflows/builder-and-execution). A [consulta compartilhada com a 08.2](src/Northwind.Infrastructure/AI/Workflows/OrderLookup.cs) repassa o token de cancelamento ao serviço. A preparação seleciona o ID e as datas. A última etapa redige a resposta.

Com chamadas diretas, o código chamador aguardaria a consulta e passaria o resultado para `Reply(PrepareDelivery(result))`. Essa opção é mais simples para uma sequência curta e fixa. No grafo, podemos acompanhar cada etapa pelos eventos de execução.

Execute os [testes](tests/Northwind.Infrastructure.Tests/DeliverySupportWorkflowTests.cs) e inspecione `run.OutgoingEvents` após `RunAsync`.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~DeliverySupportWorkflowTests
```

| Cenário | Eventos e resultado |
|---|---|
| 10248 ou 10249 | Três eventos `ExecutorInvokedEvent` na ordem do grafo e um `WorkflowOutputEvent` com a resposta. |
| 99999 | As três etapas executam. A resposta informa que o pedido não existe. |
| Falha simulada no repositório | Apenas `GetOrder` inicia. O fluxo registra `ExecutorFailedEvent` e termina sem resposta. |

### Aula 08.4 · Conditional Workflows

“Posso cancelar meu pedido?” O [CancellationInquiryWorkflow](src/Northwind.Infrastructure/AI/Workflows/CancellationInquiryWorkflow.cs) consulta o pedido e orienta o cliente conforme a [política de cancelamento](Knowledge/Policies/cancellation.md). O fluxo não registra uma aprovação nem cancela pedidos.

Na 08.3, a resposta variava dentro de um único Executor. Aqui, cada [`AddEdge<OrderLookup>`](https://learn.microsoft.com/dotnet/api/microsoft.agents.ai.workflows.workflowbuilder.addedge) recebe um predicado que decide se a mensagem segue para aquele destino. Os quatro predicados cobrem os estados atuais sem sobreposição. `WithOutputFrom` permite que qualquer um dos quatro destinos publique a resposta.

| Pedido de teste | Resultado da consulta | Executor após `GetOrder` |
|---|---|---|
| 10249 | Pending | `ExplainConfirmation` |
| 10248 | Shipped | `ExplainShipment` |
| 10251 | Cancelled apenas no banco de teste | `ReportCancellation` |
| 99999 | `Details` nulo | `ReportMissingOrder` |

Execute os [testes](tests/Northwind.Infrastructure.Tests/CancellationInquiryWorkflowTests.cs) com um ponto de interrupção após `RunAsync`. Inspecione `steps` e `output.Data`. Cada caso deve mostrar a consulta, exatamente um destino e uma resposta. O teste prepara o pedido 10251 em SQLite em memória e compara os detalhes do pedido consultado antes e depois do fluxo.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~CancellationInquiryWorkflowTests
```

### Aula 08.5 · Concurrent Workflows

“Posso cancelar o pedido 10249?” O [CancellationContextWorkflow](src/Northwind.Infrastructure/AI/Workflows/CancellationContextWorkflow.cs) reúne o pedido e os trechos de políticas para uma resposta posterior. A pergunta de busca é fixa e independe do status. O fluxo não altera o pedido.

```text
        ┌─ GetOrder ──────── OrderLookup ──┐
Start ──┤                                  ├── Combine → CancellationContext
        └─ SearchPolicies ── PolicyLookup ─┘
```

`AddFanOutEdge` distribui o ID. `InProcessExecution.Concurrent.RunAsync` permite que as consultas se sobreponham. A [barreira de fan-in](https://learn.microsoft.com/dotnet/api/microsoft.agents.ai.workflows.workflowbuilder.addfaninbarrieredge) aguarda uma mensagem de cada origem e as entrega separadamente. Cada execução cria seu próprio `Combine`, que publica uma única saída ao receber ambas, em qualquer ordem.

Para duas chamadas isoladas, iniciar as duas tarefas e aguardar `Task.WhenAll` é mais simples. No grafo, as dependências e os eventos de cada etapa ficam explícitos. Evite operações simultâneas sobre o mesmo `DbContext`. O método [PolicyIngestion.SearchAsync](src/Northwind.Infrastructure/AI/Knowledge/PolicyIngestion.cs) aceito por `Build` abre seu próprio contexto. Os testes simulam a busca sem SQL Server ou embeddings reais.

Nos [testes](tests/Northwind.Infrastructure.Tests/CancellationContextWorkflowTests.cs), execute `BothLookupsStartBeforeEitherCanFinish`. Cada consulta aguarda o início da outra. Inspecione `message` em `Combine.HandleAsync` e compare as duas chamadas. O limite de dez segundos protege o teste contra bloqueios.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~CancellationContextWorkflowTests
```

Uma lista vazia indica busca sem resultados. `Policies == null` sinaliza indisponibilidade da busca. Uma falha na consulta do pedido impede a saída consolidada. As duas consultas recebem o token de cancelamento do fluxo.

### Aula 08.6 · Agents in Workflows

`SupportAgentFactory.CreateCancellationSupportAgent()` cria um agente sem ferramentas e sem pesquisa automática de políticas. O Workflow já consulta o pedido e as políticas. No teste `CancellationSupportUsesSuppliedContextWithoutToolsOrPolicySearch`, inspecione `messages` e `options.Tools` no `ScriptedClient`.

O [CancellationSupportWorkflow](src/Northwind.Infrastructure/AI/Workflows/CancellationSupportWorkflow.cs) reutiliza as consultas concorrentes da Aula 08.5. Em `Build(orders, search, agent)`, `Combine` usa `SendMessageAsync` para encaminhar o contexto ao Executor `SupportAgent`. Ele cria uma sessão por execução e publica o texto da resposta.

Nos [testes da Aula 08.6](tests/Northwind.Infrastructure.Tests/CancellationSupportWorkflowTests.cs), depure `SupportAgentReceivesOnlyTheCurrentOrderAndPolicyResults`. Em `BuildPrompt`, compare os trechos encontrados, a lista vazia e a pesquisa indisponível. Em `ReplyAsync`, observe a sessão criada para cada pedido.

Para testar manualmente, inicie a API com `dotnet run --project src/Northwind.Api` no diretório Northwind. Execute os dois blocos da Aula 08.6 em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http). Ambos recebem `{"orderId":10249}` e retornam `orderId` e `answer`. A consulta não cancela o pedido. Para comparar um pedido pendente com o enviado 10248, confirme o status atual pelo GET e use o mesmo ID pendente nas duas rotas.

| POST | Modelo que redige a resposta |
|---|---|
| `/api/support/ollama/workflows/cancellation` | Ollama |
| `/api/support/foundry/workflows/cancellation` | Foundry (a API envia à Azure o número e a situação do pedido, a regra aplicável e os trechos recuperados) |

As duas rotas consultam o SQL Server e usam o Ollama para gerar o embedding da pesquisa. Veja [Como indexar as políticas com Ollama](#como-indexar-as-políticas-com-ollama). Se a pesquisa estiver indisponível, o agente recebe essa indicação. Para depurar, pare em `CancellationSupportWorkflow.AskAsync` e em `ReplyAsync`.

O [NativeCancellationSupportWorkflow](src/Northwind.Infrastructure/AI/Workflows/NativeCancellationSupportWorkflow.cs) usa o mesmo contexto e o mesmo prompt. Como no [exemplo .NET da Microsoft](https://learn.microsoft.com/en-us/agent-framework/workflows/agents-in-workflows), o agente acumula mensagens até receber o sinal de turno.

```mermaid
flowchart LR
    Combine -->|CancellationContext| PrepareTurn
    PrepareTurn -->|1. ChatMessage| A[Agente nativo]
    PrepareTurn -->|2. TurnToken| A
    A --> AgentResponseEvent
```

| Abordagem | Quem inicia o turno | Como o teste lê a resposta |
|---|---|---|
| Executor usado pela API | `ReplyAsync` cria a sessão e chama `RunAsync` | `WorkflowOutputEvent.Data` contém o texto |
| Agente registrado com `BindAsExecutor` | O framework gerencia a sessão e processa o `TurnToken` | `AgentResponseEvent.Response.Text` contém a resposta agregada |

Depure o mesmo teste com `native: true`. Pare em `PrepareTurn.HandleAsync` e depois no `ScriptedClient`. O parâmetro `emitEvents: false` desativa os eventos incrementais. A opção `EmitAgentResponseEvents = true` solicita a resposta agregada. Compare os três pedidos e confira que cada chamada recebe uma única mensagem de usuário.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~CancellationSupportWorkflowTests
```

A API foi testada manualmente com Foundry. A comparação com Ollama ficou opcional após o timeout. A variante nativa é exercitada com cliente simulado.

### Aula 08.7 · Multi-Agent Orchestration

O [MultiAgentCancellationWorkflow](src/Northwind.Infrastructure/AI/Workflows/MultiAgentCancellationWorkflow.cs) usa [orquestração concorrente](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/concurrent) com entradas diferentes para cada especialista.

```mermaid
flowchart LR
    Start --> GetOrder --> OrderAgent
    Start --> SearchPolicies --> PolicyAgent
    OrderAgent -->|OrderAnalysis| Combine
    PolicyAgent -->|PolicyAnalysis| Combine
    Combine -->|ChatMessage + TurnToken| SupportAgent
```

O `OrderAgent` recebe os fatos do pedido. O `PolicyAgent` resume as condições por status sem conhecer o pedido. Se faltar o pedido ou não houver trechos disponíveis, o ramo correspondente envia essa informação sem chamar o modelo. O `Combine` usa o status original para determinar a regra em C# e entrega as duas análises ao agente nativo. Uma falha de inferência interrompe a resposta.

Nos [testes](tests/Northwind.Infrastructure.Tests/MultiAgentCancellationWorkflowTests.cs), execute `SpecialistsOverlapAndOnlySupportReceivesBothAnalyses`. Cada especialista espera o início do outro. Inspecione as duas entradas em `Combine.HandleAsync` e confira a chamada final no `ScriptedClient`.

Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), compare as rotas Foundry da 08.6 e da 08.7 com o mesmo `orderId` (por exemplo, 10251). A rota `POST /api/support/foundry/workflows/multi-agent/cancellation` envia dados do pedido, trechos e análises à Azure. A pesquisa continua usando embeddings do Ollama.

### Aula 08.8 · Checkpointing

Com um `CheckpointManager`, o framework registra um [checkpoint](https://learn.microsoft.com/en-us/agent-framework/workflows/checkpoints) ao final de cada rodada de execução (`superstep`). A rodada só termina quando todos os executores ativos nela terminam. No fluxo sequencial de entrega, cada rodada executa uma etapa.

Em [CheckpointingWorkflowTests](tests/Northwind.Infrastructure.Tests/CheckpointingWorkflowTests.cs), execute `ResumesAfterLookupWithoutReadingOrderAgain`. A execução original termina para termos uma resposta de referência. Ao retomar do primeiro checkpoint, a mensagem de `GetOrder` já está disponível. Apenas `PrepareDelivery` e `Reply` devem rodar novamente. O contador de leituras deve continuar em 1.

O gerenciador em memória perde os dados quando o processo termina. Retomar também não desfaz gravações externas. Antes de repetir uma etapa que altera um pedido, considere como evitar duplicar a operação.

O [CheckpointingWorkflow](src/Northwind.Infrastructure/AI/Workflows/CheckpointingWorkflow.cs) usa duas etapas, `GetOrder → SupportAgent`. Cada chamada a `RunAsync` ou `ResumeAsync` monta uma nova instância do grafo. O construtor recebe o `CheckpointManager`, permitindo escolher entre memória e arquivos.

Execute `ResumesAfterAgentTimeout`. Pare em `workflow.ResumeAsync` e inspecione `failure`, `original.Checkpoints` e `repository.Reads`. O cliente simula um timeout na primeira tentativa. O teste escolhe explicitamente o checkpoint após a consulta. O agente recebe os mesmos fatos em uma nova sessão. Ao final, confira duas tentativas e uma leitura.

Em `LookupFailureLeavesNoOrderToResume`, a consulta falha antes de concluir a primeira rodada. A lista de checkpoints fica vazia. Assim que o repositório voltar a responder, inicie outra execução com `RunAsync`.

#### Retomada a partir de arquivos JSON

Em `ResumesFromDiskAfterReopeningStore`, pare em `using var reopened` e abra `directory.FullName` no explorador. O primeiro armazenamento já foi fechado. O teste cria outro agente e outro gerenciador com `CheckpointManager.CreateJson` sobre a mesma pasta. O par `SessionId` e `CheckpointId` identifica o ponto salvo após a consulta. Confirme que o agente recebe o pedido 10248 com status `Shipped` e que `repository.Reads` continua em 1.

O teste usa dados sintéticos e apaga a pasta temporária ao terminar. Os dois identificadores permanecem em variáveis locais durante o teste.

**Validação final da 08.8 em dois processos.** Em um experimento separado com dados sintéticos, o primeiro processo consultou o pedido 10248 uma vez, simulou um timeout do agente e gravou `SessionId` e `CheckpointId` junto aos arquivos JSON. Após o encerramento, outro processo abriu a pasta, reconstruiu `CheckpointInfo` e chamou `ResumeAsync` com o repositório configurado para falhar. Apenas `SupportAgent` executou. O agente recebeu o pedido 10248 com status `Shipped` e o contador de leituras ficou em zero.

### Módulo 09 · Multi-Agent Systems

Plano para .NET 10 e Microsoft.Agents.AI.Workflows 1.19.0. Usaremos os [padrões de arquitetura da Microsoft](https://learn.microsoft.com/en-us/azure/architecture/ai-ml/guide/ai-agent-design-patterns/) e os [exemplos .NET](https://github.com/microsoft/agent-framework/tree/main/dotnet/samples/03-workflows/Orchestration), conferindo cada API no pacote local.

| Aula | Caso Northwind | Critério de validação |
|---|---|---|
| 09.1 · Fundamentos e estratégias | Comparar uma consulta simples, o fluxo da 08.7 e um atendimento que muda de assunto. | Justificar quem escolhe o próximo turno, quais dados circulam e quando parar. |
| 09.2 · [Handoff](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/handoff) | Transferir o atendimento da triagem para o especialista em entregas ou em políticas. | Verificar o responsável pelo turno seguinte, o contexto recebido e os limites de transferência. |
| 09.3 · [Group Chat](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/group-chat) | Fazer um revisor conferir a resposta de atendimento contra os fatos do pedido. | Encerrar após aprovação ou limite de rodadas e identificar uma promessa de entrega sem evidência. |
| 09.4 · [Magentic](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/magentic) | Investigar uma reclamação aberta envolvendo entrega e políticas. | Observar o plano, a reação à falta de evidências e a parada sem progresso. |
| 09.5 · Avaliação comparativa | Executar casos comuns com a estratégia mais simples e as alternativas pertinentes. | Comparar fidelidade aos fatos, chamadas, turnos e falhas com clientes simulados. Medir latência e tokens quando disponíveis em execução real. |

### Aula 09.1 · Fundamentos e estratégias de orquestração multiagente

Na 08.7 o grafo já sabe quem participa. O `PolicyAgent` não precisa conhecer o pedido e só o `SupportAgent` recebe ambas as análises. Se o cliente muda de assunto, precisamos decidir se basta consultar outra ferramenta ou se outro agente deve assumir a conversa. Transferir a conversa não concede autorização para cancelar pedidos.

**Conclusão da 09.1.** A dependência de dados determina a ordem das tarefas. Uma pesquisa específica por status precisa esperar a consulta do pedido. Na 08.7 a pesquisa genérica pode rodar em paralelo porque o status só é necessário ao aplicar a regra.

### Aula 09.2 · Handoff Orchestration

Em [SupportHandoff](src/Northwind.Infrastructure/AI/MultiAgent/Handoff/SupportHandoff.cs), o código define os caminhos permitidos e o modelo escolhe uma ferramenta de transferência. O especialista pode responder diretamente ou devolver o atendimento à triagem quando o assunto muda.

```mermaid
flowchart LR
    T[TriageAgent] <--> O[OrderAgent]
    T <--> D[DeliveryAgent]
    T <--> P[PolicyAgent]
```

A [SupportAgentFactory](src/Northwind.Infrastructure/AI/Agents/SupportAgentFactory.cs) limita as ferramentas de negócio de cada especialista. Pedidos consulta status, entregas consulta a data solicitada e políticas usa o provedor de pesquisa quando configurado. Nenhum participante pode executar cancelamentos.

Como no [exemplo .NET](https://github.com/microsoft/agent-framework/blob/main/dotnet/samples/03-workflows/Orchestration/Handoff/Program.cs), mantemos um `StreamingRun` por conversa. Na versão 1.19.0, `AskAsync` envia a mensagem e um `TurnToken`. Por padrão, uma nova pergunta volta à triagem. Com `EnableReturnToPrevious()`, quem pediu o número do pedido recebe a resposta diretamente.

Escolhemos um limite de 12 etapas internas (`supersteps`) por pergunta para detectar ciclos. A contagem inclui etapas de controle. Em caso de erro, descarte a execução com `await using`.

**Revisão da 09.2.** Execute os [testes de Handoff](tests/Northwind.Infrastructure.Tests/SupportHandoffTests.cs) com o framework real e respostas simuladas, sem credenciais.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~SupportHandoffTests
```

1. Em `OrderAgentKeepsTheNextTurn`, pare em `var tools`. Quando o cliente responde apenas “10248”, confira o histórico e a presença de `GetOrderStatus`. O repositório deve registrar uma leitura.
2. Em `DeliveryReturnsToTriageForPolicyQuestions`, acompanhe as chamadas 3 a 5. Identifique quem recebe a mudança de assunto, quem escolhe o destino e quem responde. O teste simula a ausência de referências.
3. Em `StopsRepeatedTransfers`, observe `steps` em `AskAsync`. O cliente simulado sempre solicita outra transferência. O limite deve interromper o ciclo antes do timeout de segurança do teste.

#### Handoff via HTTP com Ollama

Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), execute as duas requisições da 09.2 em ordem. A primeira envia apenas `message` a `POST /api/support/ollama/multi-agent/handoff`. A segunda reutiliza o `sessionId` recebido e informa o pedido 10248. Na API em execução, a consulta usa o SQL Server configurado.

O [HandoffInquiry](src/Northwind.Infrastructure/AI/MultiAgent/Handoff/HandoffInquiry.cs) mantém a execução e o escopo das ferramentas em memória por conversa. As perguntas da mesma sessão são processadas uma por vez. Após 15 minutos de inatividade, falha da execução ou reinício da API, o ID anterior retorna 404. Para recomeçar, omita o ID.

O teste [LiveOllamaHandoff](tests/Northwind.Api.Tests/ApiTests.cs) usa o servidor HTTP de testes do ASP.NET Core e um repositório sintético. Com `qwen3.5:2b`, a execução levou 3 min 26 s. Os dois turnos mantiveram o mesmo ID, houve leitura do repositório e a resposta ao pedido 1 incluiu `Pending`. A validação não cobre o banco real nem a busca de políticas.

```powershell
$env:AI__Ollama__Endpoint = "http://localhost:11434"
$env:NORTHWIND_LIVE = "1"
try {
    dotnet test tests/Northwind.Api.Tests --filter FullyQualifiedName~LiveOllamaHandoff
} finally {
    Remove-Item Env:NORTHWIND_LIVE
}
```

### Aula 09.3 · Group Chat Orchestration

O cliente pergunta se a entrega está garantida para 17 de janeiro. O pedido registra essa data apenas como solicitada. O atendimento redige uma resposta e o revisor compara o texto com os fatos. Ambos recebem a mesma conversa, incluindo as correções anteriores.

O [DeliveryGroupChat](src/Northwind.Infrastructure/AI/MultiAgent/GroupChat/DeliveryGroupChat.cs) consulta `OrderService.GetOrderDetailsAsync` uma vez. A primeira mensagem contém a pergunta e os fatos originais. Assim, o revisor consegue confrontar a data do rascunho com a do pedido mesmo quando o autor reproduz a informação incorretamente. Nenhum participante recebe ferramentas.

O [RoundRobinGroupChatManager](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/group-chat) alterna entre `SupportAgent` e `ReviewerAgent`. Cada participação conta como uma iteração. Com `MaximumIterationCount = 4`, há espaço para duas versões e duas revisões. O grupo pode parar no segundo turno. Para publicar a resposta, conferimos se a última mensagem é `APPROVED` do revisor e se a anterior é um texto do atendimento.

Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), execute a requisição da 09.3 com o pedido 10249. Cada chamada a `POST /api/support/ollama/multi-agent/group-chat` inicia um grupo independente. Pedido inexistente retorna 404 sem chamar o modelo. Uma revisão concluída retorna 200. Confira `requiresReview` antes de exibir `answer`. Se faltar aprovação, a resposta vem nula e nenhuma tarefa humana é criada automaticamente.

**Revisão da 09.3.** Nos [testes do grupo](tests/Northwind.Infrastructure.Tests/DeliveryGroupChatTests.cs), depure `OnlyAnExplicitReviewReleasesTheLatestDraft` com `REVISE: Remove the guarantee.`. Na terceira chamada, procure a correção em `messages`. Em `WorkflowOutputEvent`, compare `history[^1]` e `history[^2]`. Qual mensagem pertence ao cliente? Repita com `NOT APPROVED` e observe por que testar apenas se o texto contém `APPROVED` seria insuficiente.

```powershell
dotnet test --filter FullyQualifiedName~GroupChat
```

**Validação com Ollama.** Em `LiveOllamaGroupChat`, o servidor HTTP de testes usa o pedido sintético 1, com data solicitada de 2026-01-02. O teste verifica uma leitura, a aprovação e a presença da data e de “not guaranteed” na resposta em inglês. O `qwen3.5:2b` excedeu o limite de dez minutos do cliente HTTP. O `qwen2.5:1.5b` inicialmente aprovou um texto sem a data no formato pedido. Após explicitar o formato e a ressalva nas instruções dos dois participantes, o teste passou em 19 segundos. A aprovação pelo modelo ainda pode falhar em outras execuções.

Para repetir no servidor local, ajuste o endereço do Ollama e execute em uma nova sessão PowerShell.

```powershell
$env:AI__Ollama__Endpoint = "http://localhost:11434"
$env:AI__Ollama__ModelName = "qwen2.5:1.5b"
$env:NORTHWIND_LIVE = "1"
dotnet test tests/Northwind.Api.Tests --filter FullyQualifiedName~LiveOllamaGroupChat
```

### Aula 09.4 · Magentic Orchestration

“Meu pedido 10248 foi enviado? Por que ainda não chegou?” O status `Shipped` confirma o envio. A base Northwind não possui rastreamento da transportadora para explicar a causa do atraso.

Em [OrderInvestigation](src/Northwind.Infrastructure/AI/MultiAgent/Magentic/OrderInvestigation.cs), o gerente pode consultar status com `OrderAgent`, data solicitada com `DeliveryAgent` e referências de cancelamento com `PolicyAgent`. As descrições informam as capacidades de cada agente ao gerente. Nenhum participante recebe a ferramenta de cancelamento.

O [Magentic](https://learn.microsoft.com/en-us/agent-framework/workflows/orchestrations/magentic) organiza fatos e plano no *Task Ledger*. A cada atualização do *Progress Ledger*, observe se houve avanço, quem deve falar e se o pedido foi atendido. Para este exemplo escolhemos seis rodadas de coordenação, limite de estagnação dois e um replanejamento. Cada rodada pode envolver mais de uma chamada ao modelo.

**Revisão da 09.4.** Execute [OrderInvestigationTests](tests/Northwind.Infrastructure.Tests/OrderInvestigationTests.cs) com o framework 1.19.0 e respostas simuladas, sem credenciais.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~OrderInvestigationTests
```

1. Em `ManagerDelegatesStatusAndReportsMissingTracking`, inspecione `FullTaskLedger` no evento de criação do plano. Acompanhe `NextSpeaker` e a leitura única do pedido. A resposta final informa a limitação de rastreamento.
2. Em `ReplansWhenTheCarrierHasNoTrackingData`, pare em `trace.Progress.Add`. O teste copia os valores durante a execução porque o conteúdo do registro pode mudar. Compare a sequência observada com `MagenticReplannedEvent`. Mesmo ao terminar, o gerente não marcou a solicitação como satisfeita.

**Grafana · 09.4.** Em uma nova execução, abra o span HTTP da rota `magentic`. Os eventos `magentic.plan_created`, `magentic.progress` e `magentic.replanned` mostram as decisões do gerente. Compare `magentic.next_speaker` com os spans `invoke_agent` para verificar se o especialista selecionado executou. Confira `magentic.replan_count` e `magentic.requires_review` no fim da requisição. Os eventos não incluem a pergunta, o plano ou a resposta.

#### Investigação de entrega e cancelamento via HTTP

Em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http), use a requisição da 09.4 para uma investigação independente. Para uma consulta simples de status, continue usando a rota de atendimento da Aula 01.

```http
POST http://localhost:5080/api/support/ollama/multi-agent/magentic
Content-Type: application/json

{"orderId":10248,"question":"My order has not arrived. What is its status? Why is it late and can I cancel it?"}
```

O serviço consulta o pedido antes de iniciar o plano e inclui o status e a data solicitada na tarefa. Os especialistas podem consultar novamente apenas o pedido da requisição. O gerente pode pedir ao `PolicyAgent` que pesquise referências. A investigação não executa cancelamentos.

Com HTTP 200, `replans` informa quantas vezes o plano foi revisto. Se o último registro de progresso não confirmar a conclusão ou faltar texto final, a API retorna `requiresReview: true` e `answer: null`. Esse sinal não cria uma tarefa humana. A avaliação do gerente não garante a correção factual. Entrada inválida retorna 400, pedido ausente 404, indisponibilidade 503 e timeout do serviço 504.

Nos [testes da API](tests/Northwind.Api.Tests/ApiTests.cs), compare os casos de `MagenticHandlesMissingPoliciesAndStalls`. A busca simulada retorna zero referências. Compare a resposta que explicita a limitação com o caso `stall`, que retém o resultado após um replanejamento.

```powershell
dotnet test tests/Northwind.Api.Tests --filter FullyQualifiedName~MagenticHandles
```

**Validação real da 09.4.** O teste `LiveOllamaMagentic` passou em 3 min 4 s com `qwen2.5:1.5b` e o servidor HTTP de testes. O repositório fornece o pedido sintético 1 e a busca de políticas retorna uma lista vazia. O teste verificou a conclusão indicada pelo gerente e a presença de `Pending` na resposta. A redação sobre cancelamento, o SQL Server e a pesquisa vetorial real ficaram fora dessa validação.

Para repetir em uma nova sessão PowerShell, ajuste o endereço do Ollama.

```powershell
$env:AI__Ollama__Endpoint = "http://localhost:11434"
$env:AI__Ollama__ModelName = "qwen2.5:1.5b"
$env:NORTHWIND_LIVE = "1"
dotnet test tests/Northwind.Api.Tests --filter FullyQualifiedName~LiveOllamaMagentic
```

### Aula 09.5 · Avaliação e decisões arquiteturais

Os [testes comparativos](tests/Northwind.Infrastructure.Tests/MultiAgentEvaluationTests.cs) usam o pedido sintético 10249. A primeira pergunta pede a data solicitada em `yyyy-MM-dd` e pergunta se a entrega está garantida. Verifique separadamente a data (17 de janeiro de 2026), a ressalva sobre a garantia e o formato. Os testes simulados verificam a passagem dos fatos e a quantidade de chamadas previstas no roteiro. A qualidade da redação depende do modelo real.

| Estratégia | Chamadas simuladas ao modelo | Quando usar no Northwind |
|---|---:|---|
| Sequential · 08.3 | 0 | Consulta com ID conhecido e resposta fixa em C#. O fluxo recebe apenas o ID. |
| Single-Agent | 2 | Pergunta livre que exige uma ferramenta e uma resposta. |
| Handoff | 3 | Triagem e transferência quando o especialista precisa assumir a conversa. |
| Group Chat | 2 | Redação e aprovação imediata. Uma correção com nova revisão leva a quatro turnos. |
| Concurrent · 08.7 | 3 | Cancelamento com duas análises independentes e uma síntese. |
| Magentic · 09.4 | 7 | Investigação com plano adaptativo. Contagem do roteiro de status e rastreamento do pedido 10248 em `OrderInvestigationTests`. |

As quatro primeiras linhas tratam de entrega. Cada uma faz uma leitura. Para cancelamento, as aulas 08.6 e 08.7 consultam os mesmos fatos e referências em paralelo. A 08.6 usa uma chamada ao modelo. A 08.7 usa três com referências e duas quando a pesquisa falha, pois dispensa o especialista em políticas. Nos dois casos a decisão de exigir confirmação permanece em C#. A validação visual dos eventos da 09.4 no Grafana continua opcional.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~MultiAgentEvaluationTests
```

Para comparar respostas reais, em uma nova sessão PowerShell ajuste o servidor local. A ordem é agente único, grupo, grupo e agente único. Cada execução começa com histórico novo. O cronômetro inclui toda a operação e os tokens vêm apenas dos spans `chat` da Aula 04. Um valor `n/a` indica medição incompleta.

```powershell
$env:AI__Ollama__Endpoint = "http://localhost:11434"
$env:AI__Ollama__ModelName = "qwen2.5:1.5b"
$env:NORTHWIND_LIVE = "1"
dotnet test tests/Northwind.Infrastructure.Tests -c Release --filter FullyQualifiedName~CompareDeliveryWithOllama --logger "console;verbosity=detailed"
```

**Amostra local com qwen2.5:1.5b.** Cada execução fez duas chamadas e uma leitura. O teste real registra o texto para avaliação manual. Passar no teste confirma a coleta dos spans. A comparação de qualidade abaixo foi feita lendo as respostas.

| Ordem | Estratégia | Tempo total | Tokens de entrada | Tokens de saída |
|---|---|---:|---:|---:|
| 1 | Single-Agent | 8,58 s | 1377 | 57 |
| 2 | Group Chat | 10,82 s | 386 | 94 |
| 3 | Group Chat | 7,04 s | 355 | 63 |
| 4 | Single-Agent | 7,02 s | 1378 | 58 |

**Médias por consulta ao pedido 10249**

| Estratégia | Tempo | Tokens de entrada | Tokens de saída | Total de tokens |
|---|---:|---:|---:|---:|
| Single-Agent | 7,80 s | 1.377,5 | 57,5 | 1.435 |
| Group Chat | 8,93 s | 370,5 | 78,5 | 449 |

Nesta amostra, o Group Chat consumiu **68,7% menos tokens** e levou **1,13 s a mais** por consulta, em média. A economia veio da entrada. O grupo gerou mais tokens de saída.

As quatro respostas acertaram a data em formato ISO e ressalvaram a ausência de garantia. A segunda continha campos de modelo de carta como `[Customer]`. Em uma execução preliminar o grupo aprovou a data correta por extenso. Para esta consulta, prefira a resposta fixa quando o ID e a intenção já forem conhecidos. Para texto livre, comece com um agente. Reserve a revisão para situações que justifiquem uma segunda avaliação.

O grupo recebeu os fatos em JSON e o agente único recebeu ferramentas. A diferença de tokens inclui essas escolhas de implementação. Duas medições por estratégia não bastam para prever a latência em produção. Para estimar custo em um provedor tarifado, aplique as tarifas de entrada e saída separadamente. A amostra local não mede custo monetário.

**Conclusão do módulo 09.** Antes de trocar a arquitetura, repita a consulta com um agente que receba apenas a ferramenta de data de entrega. A Aula 10.4 retoma esse experimento mantendo o modelo, a pergunta e os critérios de qualidade dentro de cada comparação.

### Módulo 10 · Provider Independence

O Northwind usa a mesma fábrica para atender com Ollama e Microsoft Foundry. A comparação do pedido 10248 mostrou por que vale conferir os fatos além do formato. Todas as 12 consultas medidas na 10.4 retornaram HTTP 200, mas só 9 responderam corretamente.

| Aula | Pergunta para revisão |
|---|---|
| [10.1 · IChatClient](#aula-101--provider-independence-e-ichatclient) | Onde o cliente de cada SDK passa a oferecer o contrato comum? |
| [10.2 · Injeção de dependência](#aula-102--seleção-por-dependency-injection-e-reutilização-do-agente) | Como cada rota seleciona o cliente e mantém as sessões isoladas? |
| [10.3 · Ferramentas e schema](#aula-103--function-calling-e-structured-output) | Como confirmar se o modelo consultou o pedido antes de preencher o JSON? |
| [10.4 · Avaliação](#aula-104--avaliação-comparativa) | Quanto mudou o consumo de tokens ao oferecer só a ferramenta de data? |
| [10.5 · Fallback](#aula-105--resiliência-e-fallback-em-consultas-de-leitura) | Qual parte da operação pode ser repetida sem consultar o pedido de novo? |

**Revisão local sem Azure, Ollama ou SQL Server.** Na pasta `Northwind`, execute os testes abaixo. O filtro inclui os dois casos simulados da 10.4 e os seis casos da 10.5. O fallback existe apenas no exemplo de teste. As rotas reais continuam usando o provedor escolhido pelo cliente.

```powershell
dotnet test tests/Northwind.Infrastructure.Tests --filter "FullyQualifiedName~ExposesExpectedToolsToModel|FullyQualifiedName~DeliveryFallbackTests"
```

### Aula 10.1 · Provider Independence e IChatClient

Em [DependencyInjection.cs](src/Northwind.Infrastructure/DependencyInjection.cs), o `OllamaApiClient` implementa diretamente o [IChatClient](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai). Para o Foundry, `AsIChatClient()` adapta o `ChatClient` do SDK OpenAI. A [SupportAgentFactory](src/Northwind.Infrastructure/AI/Agents/SupportAgentFactory.cs) recebe esse contrato, compõe a telemetria e o middleware do cliente com `AsBuilder()` e cria o agente com `AsAIAgent()`. O segundo `AsBuilder()` configura o agente. Observe nos logs quantas chamadas ao modelo ocorrem durante um único `RunAsync()`.

Para repetir a comparação, confira os fatos com `GET /api/orders/10249`. Envie o mesmo corpo por POST a `/api/support/ollama/ask` e `/api/support/foundry/ask`, sem `sessionId`. A rota Foundry envia a pergunta e os resultados das ferramentas ao Azure.

```json
{"message":"What is the requested delivery date for order 10249? Use yyyy-MM-dd. Is it guaranteed?"}
```

**Resultado real da 10.1.** O pedido já estava cancelado. Os dois agentes chamaram `GetRequestedDeliveryDate` uma vez, retornaram `2026-01-17` e explicaram que a data não era garantida. A ferramenta devolve apenas a data. O Qwen também citou a descrição interna da ferramenta.

| Modelo | Chamadas de chat | Tempo HTTP no cliente | Tokens de entrada | Tokens de saída |
|---|---:|---:|---:|---:|
| Ollama · `qwen3.5:2b` | 2 | 163,72 s | 2.284 | 607 |
| Foundry · `your-deployment` (GPT-4.1 mini, 2025-04-14) | 2 | 17,73 s | 1.448 | 66 |

O trace do agente no Grafana Tempo já agrega os tokens das duas chamadas de chat. Somá-los outra vez duplicaria a contagem. Uma execução por modelo, sem aquecimento controlado, demonstra o fluxo compartilhado. A comparação de desempenho com repetições fica para a 10.4.

### Aula 10.2 · Seleção por Dependency Injection e reutilização do agente

No [SupportController](src/Northwind.Api/Controllers/SupportController.cs), a rota determina qual registro de `ICustomerSupportAgent` o ASP.NET Core resolve. A chave precisa ser indicada em cada dependência que usa o registro do Foundry.

| Rota | Agente e fábrica | IChatClient | Opções de conversa |
|---|---|---|---|
| `/api/support/ollama/ask` | Padrão, scoped | Scoped | `AI:Ollama` |
| `/api/support/foundry/ask` | Chave `"Foundry"`, scoped | Singleton | `AI:Foundry` |

Em [DependencyInjection.cs](src/Northwind.Infrastructure/DependencyInjection.cs), cada registro seleciona o cliente e a seção de configuração. O método privado `CreateSupportAgentFactory` reúne as dependências comuns. A fábrica permanece scoped porque usa ferramentas e opções do escopo atual. O cliente Foundry pode ser compartilhado sem compartilhar a conversa. [SupportAgentSessions](src/Northwind.Infrastructure/AI/Agents/SupportAgentSessions.cs) procura cada conversa pelo nome do agente e pelo ID. As duas classes de atendimento preservam nomes distintos e tratam exceções específicas dos SDKs em `AskAsync`.

Os [testes de composição](tests/Northwind.Api.Tests/CompositionTests.cs) comparam dois escopos e usam respostas distintas de clientes simulados para detectar uma troca acidental de provedor nas rotas. Execute `dotnet test tests/Northwind.Api.Tests --filter FullyQualifiedName~CompositionTests` sem depender de SQL Server, Ollama ou Azure.

### Aula 10.3 · Function Calling e Structured Output

Execute os blocos da 10.3 em [Northwind.Api.http](src/Northwind.Api/Northwind.Api.http) sem reutilizar sessões. Para a pergunta sobre status e data do pedido 10248, separe três verificações.

1. **Ferramentas.** Confira os spans `execute_tool` no Grafana Tempo. Em `ask`, duas consultas específicas ou uma consulta de detalhes podem fornecer os fatos. Em `structured`, [CustomerSupportInstructions.Structured](src/Northwind.Infrastructure/AI/Instructions/CustomerSupportInstructions.cs) pede `GetOrderDetails` para cada pedido. Mudam as instruções e o formato solicitado.
2. **Contrato.** [SupportAgentSessions](src/Northwind.Infrastructure/AI/Agents/SupportAgentSessions.cs) envia o schema com `ForJsonSchema<CustomerSupportResponse>`, verifica aprovações pendentes e valida o resultado tipado. Em streaming, aguarde `done.answer`. Um HTTP 200 seguido de `error` indica falha.
3. **Fatos.** Compare a mensagem e os campos de `orders` com `GET /api/orders/10248`. Nesta execução, o pedido estava `Shipped` com data solicitada `2026-01-16`. Uma data diferente pode passar na validação de tipo e ainda estar errada.

Os [testes de respostas inválidas](tests/Northwind.Infrastructure.Tests/AgentTests.cs) cobrem também `Delivered` fora dos status aceitos e a data impossível `2026-02-30`, com e sem streaming.

**Resultados reais.** Uma execução por combinação. Todos os endpoints retornaram HTTP 200. Os quatro resultados estruturados passaram pela validação C# e ambos os streams terminaram com `done`.

| Modelo | Rota | Chamadas de chat | Ferramentas executadas | Status e data corretos |
|---|---|---:|---|---|
| Qwen 3.5 2B | ask | 2 | GetOrderStatus, GetRequestedDeliveryDate | Sim |
| GPT-4.1 mini | ask | 2 | GetOrderStatus, GetRequestedDeliveryDate | Sim |
| Qwen 3.5 2B | structured | 1 | Nenhuma | Não |
| GPT-4.1 mini | structured | 2 | GetOrderDetails | Sim |
| Qwen 3.5 2B | structured/stream | 1 | Nenhuma | Não |
| GPT-4.1 mini | structured/stream | 2 | GetOrderDetails | Sim |

O Qwen devolveu `orders: []` nas duas respostas estruturadas. Na primeira, prometeu consultar o pedido e sugeriu cancelamento. No streaming, pediu o ID já informado e sugeriu ao cliente chamar a ferramenta. Mencionar a função no texto não a executa. O array vazio continua legítimo em saudações e consultas sem resultados. Estes casos mostram uma falha observada na combinação de ferramentas e schema, sem isolar a causa entre modelo, adaptador e instruções.

### Aula 10.4 · Avaliação comparativa

O Qwen 3.5 2B é um modelo pequeno para estudo. Compare primeiro as variantes dentro de cada modelo. A infraestrutura, o modelo e a tokenização mudam entre Ollama e Foundry. Três repetições por variante descrevem este laboratório e não estimam confiabilidade em produção.

**Pedido 10248 · API com SQL Server e RAG.** Confira o GET e use os blocos `ask` e `structured` da 10.3. Execute uma requisição por vez e abra uma sessão nova a cada chamada. Por provedor, aqueça uma vez em cada rota e descarte esse par. Meça três pares alternando a ordem, começando por `structured`. O Foundry também usa o Ollama para embeddings. No Tempo, confira `execute_tool` e leia os tokens do span `invoke_agent` uma única vez. Conte como acerto a consulta com ferramenta que informa Shipped e 2026-01-16, inclusive no item 10248 de `orders` quando estruturado. Confira a mensagem mesmo com HTTP 200.

| Modelo e rota | Acertos | Ferramentas por consulta | Mediana HTTP | Média de tokens de entrada / saída |
|---|---:|---|---:|---:|
| Qwen 3.5 2B · ask | 3/3 | Status e data | 121,13 s | 2.322,7 / 402 |
| Qwen 3.5 2B · structured | 0/3 | Nenhuma | 103,27 s | 1.489 / 164,3 |
| GPT-4.1 mini · ask | 3/3 | Status e data | 6,96 s | 1.471 / 89,3 |
| GPT-4.1 mini · structured | 3/3 | Detalhes | 7,73 s | 2.494 / 101 |

As 12 consultas medidas retornaram HTTP 200. No Qwen estruturado, o primeiro resultado declarou o pedido inexistente. Os dois seguintes trouxeram a data incorreta `2024-03-15`, um com status Shipped e outro com Pending. Os três passaram pela validação do contrato sem consultar o pedido. A menor latência nessa rota inclui trabalho omitido. No Foundry, o schema e as instruções adicionais acompanharam um aumento de tokens de entrada, embora apenas uma ferramenta tenha sido executada.

**Pedido sintético 10249 · ferramentas da 09.5.** Em [ProviderEvaluationTests](tests/Northwind.Infrastructure.Tests/ProviderEvaluationTests.cs), o cliente real recebe as quatro ferramentas do atendimento ou somente `GetRequestedDeliveryDate`. `ConfigureOptions` filtra o que o modelo vê no teste. O agente mantém instruções, pergunta e histórico inicial iguais, sem RAG. O repositório em memória permite contar leituras. O tempo mede `RunAsync` e os tokens vêm de `AgentResponse.Usage`. Compare somente dentro deste experimento. Descarte a rodada zero e confira a leitura, a data ISO `2026-01-17` e a ressalva de que a entrega não é garantida. A aprovação do teste de coleta não avalia o texto.

Em uma nova sessão PowerShell, escolha um provedor por vez. Para o Foundry, configure `AI__Foundry__Endpoint` e `AI__Foundry__Deployment` com os valores de `AI:Foundry` e use `Foundry` em `NORTHWIND_EVAL_PROVIDER`. Cada execução faz oito consultas, incluindo o aquecimento. A opção Foundry envia dados fictícios ao Azure e pode gerar cobrança.

```powershell
$env:AI__Ollama__Endpoint = "http://localhost:11434"
$env:AI__Ollama__ModelName = "qwen3.5:2b"
$env:NORTHWIND_EVAL_PROVIDER = "Ollama"
dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~CompareDeliveryTools --logger "console;verbosity=detailed"
Remove-Item Env:NORTHWIND_EVAL_PROVIDER
```

| Modelo | Ferramentas oferecidas | Data ISO e ressalva | Leituras nas três rodadas | Mediana de RunAsync | Média de tokens de entrada / saída |
|---|---:|---:|---|---:|---:|
| Qwen 3.5 2B | 4 | 2/3 | 1, 1, 1 | 53,30 s | 1.866 / 341,3 |
| Qwen 3.5 2B | 1 | 2/3 | 1, 2, 1 | 66,50 s | 1.615 / 348,3 |
| GPT-4.1 mini | 4 | 3/3 | 1, 1, 1 | 7,99 s | 1.046 / 53,3 |
| GPT-4.1 mini | 1 | 3/3 | 1, 1, 1 | 7,91 s | 796 / 52 |

Com uma ferramenta, a média de entrada caiu 23,9% no GPT e 13,5% no Qwen. No Qwen, cada variante teve uma resposta vazia após uma leitura. Na variante restrita, uma execução repetiu a leitura e outra acrescentou uma hipótese sobre a transportadora sem evidência. A coluna de qualidade verifica somente a data e a ausência de garantia, incluindo a ressalva de que não era possível confirmá-la. Revise também afirmações adicionais.

Para uma intenção de data já identificada, oferecer apenas a consulta necessária reduziu a entrada nesta amostra. A mediana do Qwen aumentou e os acertos não melhoraram. Preserve o agente completo para perguntas abertas e confira os fatos com a aplicação quando o ID e a operação forem conhecidos.

### Aula 10.5 · Resiliência e fallback em consultas de leitura

O exemplo está apenas em [DeliveryFallbackTests](tests/Northwind.Infrastructure.Tests/DeliveryFallbackTests.cs). Em `AnswerAsync`, o `OrderService` lê a data uma vez. Se o pedido existe, o agente de redação da 09.3 recebe apenas o ID e a data. Em erro de conexão, HTTP 503 ou timeout identificado, o segundo cliente simulado pode redigir a resposta com os mesmos fatos. Há no máximo uma troca. Sem cliente alternativo ou se ele também falhar, o erro é propagado.

O cancelamento pelo usuário impede a troca. Um pedido inexistente dispensa os modelos. Uma promessa de consulta como “I'll check” continua sendo uma falha de conteúdo que o tratamento de transporte não detecta. Para uma resposta fixa com ID conhecido, o fluxo determinístico da 08.3 já basta.

As rotas reais continuam explícitas. O exemplo não transfere sessões, aprovações ou operações de escrita e não troca de modelo durante streaming. Antes de usar um provedor remoto, confirme se os dados podem sair do ambiente local. Não adicionamos retries nem circuit breaker.

**Exercício de revisão.** Execute `dotnet test tests/Northwind.Infrastructure.Tests --filter FullyQualifiedName~DeliveryFallbackTests`. Depure o caso 503 e confira `attempts` e `_repository.Reads`. Por que há duas tentativas de redação e só uma leitura? Compare com o cancelamento pelo usuário.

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

## SQL Server 2025 for a fresh environment

Install the .NET 10 SDK and Docker Desktop with Linux containers. Use SQL Server Developer only for development and testing. Review the [SQL Server container terms and prerequisites](https://learn.microsoft.com/en-us/sql/linux/quickstart-install-connect-docker?view=sql-server-ver17) before starting. Compose accepts the EULA. Set MSSQL_SA_PASSWORD before creating the SQL container. Only SQL Server requires this variable, so dashboard commands can run without it.

```powershell
dotnet restore
dotnet build --no-restore
dotnet test --no-build
# Install once if dotnet ef is missing
dotnet tool install --global dotnet-ef --version 10.0.16

$env:MSSQL_SA_PASSWORD = Read-Host "Strong SQL password" -MaskInput
docker compose up -d --wait
$env:ConnectionStrings__Northwind = "Server=127.0.0.1,1435;Database=Northwind;User ID=sa;Password=$env:MSSQL_SA_PASSWORD;TrustServerCertificate=True"
$ef = @('--project','src/Northwind.Infrastructure','--startup-project','src/Northwind.Api')
# Optional manual update before starting the API in Development
# dotnet ef database update @ef
```

Use PowerShell 7.1+ for MaskInput. Choose a long mixed-case password with digits and punctuation, avoiding connection string delimiters such as semicolons and quotes. Keep it for the persistent volume. Changing an environment variable won't reset an existing SQL login. Alternatively copy .env.example to .env and fill in the Compose settings. Compose reads .env, ASP.NET Core does not. Set the API connection separately. For Development persistence use `dotnet user-secrets set "ConnectionStrings:Northwind" "$env:ConnectionStrings__Northwind" --project src/Northwind.Api`. User Secrets are local and unencrypted. Never commit credentials.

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

Development OpenAPI is at http://localhost:5080/openapi/v1.json. The initial seed sets 10248 and 10250 to Shipped and 10249, 10251 and 10252 to Pending. Approved cancellations persist, so check the current status with GET before each exercise. Requested dates run from January 16 to 20, 2026 in ID order. Compare answers with GET and look for actual tool calls. [Tool support](https://ollama.com/library/qwen3.5:2b) does not guarantee reliable selection. If calls are missing, evaluate another installed tool-capable model only if resources permit. Startup validates settings, not remote capabilities.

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
