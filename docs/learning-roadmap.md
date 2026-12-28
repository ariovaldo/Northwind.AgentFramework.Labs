# Roteiro de estudo

[English overview](../README.md) · [Início](../README.pt-BR.md) · [Arquitetura](architecture.md)

Use a `main` como guia. As branches numeradas preservam o projeto ao fim de cada aula. Mantenha este guia aberto no navegador ao trocar de branch, pois os arquivos de documentação detalhada estão na `main`. Salve suas alterações antes de trocar de versão.

## 01–04 · Observar uma resposta

Siga o pedido 10248 desde a pergunta até a ferramenta. Repita a conversa com uma sessão, compare os formatos de saída e use os registros para contar chamadas.

## 05–07 · Controlar ações e fontes

Separe três decisões. Quem pode aprovar uma operação? De onde vem a política? Qual serviço conhece o estado atual do pedido? Compare uma ferramenta de escrita com uma consulta MCP.

## 08–10 · Coordenar e avaliar

Reproduza uma falha, recupere o trabalho concluído e compare quem decide o próximo passo. Conte as leituras e as chamadas ao modelo antes de avaliar o texto.

| Guia | Branch | Objetivo |
|---|---|---|
| [01 · Agent fundamentals](lessons/01-agent-fundamentals.md) | `01-agent-fundamentals` | Consultar um pedido com uma ferramenta |
| [02 · Agent sessions](lessons/02-agent-sessions.md) | `02-agent-sessions` | Continuar uma conversa |
| [03 · Streaming and structured output](lessons/03-streaming-structured-output.md) | `03-streaming-structured-output` | Comparar texto incremental e respostas tipadas |
| [04 · Middleware and observability](lessons/04-middleware-observability.md) | `04-middleware-observability` | Rastrear chamadas entre camadas |
| [05 · Human in the loop](lessons/05-human-in-the-loop.md) | `05-human-in-the-loop` | Aprovar ou recusar um cancelamento |
| [06 · Embeddings and RAG](lessons/06-embeddings-rag.md) | `06-embeddings-rag` | Recuperar trechos de políticas |
| [07 · Advanced tools and MCP](lessons/07-advanced-tools-mcp.md) | `07-advanced-tools-mcp` | Seguir uma chamada de ferramenta via HTTP |
| [08 · Workflows](lessons/08-workflows.md) | `08-workflows` | Retomar o fluxo após uma falha |
| [09 · Multi-agent systems](lessons/09-multi-agent-systems.md) | `09-multi-agent-systems` | Comparar delegação e revisão |
| [10 · Provider independence](lessons/10-provider-independence.md) | `10-provider-independence` | Simular falha sem repetir a consulta |

Para comparar o que mudou entre duas aulas consecutivas no clone, use `git diff --stat 08-workflows 09-multi-agent-systems` após acessar as duas branches. Volte com `git switch main`. Consulte o README da própria aula antes de subir serviços. As primeiras versões usam uma configuração de SQL Server diferente.
