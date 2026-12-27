# Northwind

Para carregar a base de conhecimento após clonar o projeto, siga [Como indexar as políticas com Ollama](#como-indexar-as-políticas-com-ollama).

## Progresso das aulas de Microsoft Agent Framework

**Aula 06.4 concluída · RAG integrado ao SupportAgent.** Validamos o fluxo com clientes simulados e com Ollama e SQL Server reais. As citações ainda variam entre execuções.

| Aula | Progresso | Conteúdo |
|---|---|---|
| `01-agent-fundamentals` | Concluída | Criar e executar um agente com `RunAsync`, definir instruções e consultar pedidos com três ferramentas. |
| `02-agent-sessions` | Concluída | Manter sessões isoladas e configurar a redução do histórico. |
| `03-streaming-structured-output` | Implementada | Streaming e respostas híbridas. Validação com modelos reais pendente. |
| `04-middleware-observability` | Em andamento | 04.1 concluída. 04.2 implementada com validação local e cliente simulado. |
| `05-human-in-the-loop` | Implementada | 05.1 a 05.3 validadas localmente. Próximo exercício · Revisar o fluxo HTTP com um provedor real. |
| `06-embeddings-rag` | Concluída | 06.4 · RAG integrado ao SupportAgent. A 06.3.2 · Knowledge Management API permanece adiada. |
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
