[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 10 · Provider independence

## Que parte de uma resposta pode ser repetida com outro provedor?

`IChatClient` permite trocar o cliente usado para gerar texto. A configuração de cada provedor continua distinta. Suporte a ferramentas, formato estruturado e latência precisam ser avaliados para cada combinação de modelo e tarefa.

## Simular falha sem repetir a consulta

Em `DeliveryFallbackTests`, acompanhe a leitura do pedido e a falha simulada do primeiro cliente. O segundo recebe os fatos para redigir a resposta. Confira o contador de leituras. Esse cenário é um experimento nos testes, sem troca automática global na API.

### Teste de referência

Abra [DeliveryFallbackTests.cs](../../tests/Northwind.Infrastructure.Tests/DeliveryFallbackTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 10-provider-independence
dotnet test Northwind.sln --filter "FullyQualifiedName~DeliveryFallbackTests"
```

## Exercício

Compare os testes com `ProviderEvaluationTests`. Por que repetir a redação de uma resposta tem consequências diferentes de repetir uma chamada que cancela um pedido?

[← Multi-agent systems](09-multi-agent-systems.md) · [Voltar ao início](../../README.pt-BR.md)
