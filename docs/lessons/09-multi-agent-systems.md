[Roteiro](../learning-roadmap.md) · [Laboratório](../../LAB.md)

# 09 · Multi-agent systems

## Quem decide se a resposta está pronta?

No handoff, o atendimento passa a um especialista. No Group Chat, autor e revisor alternam turnos. No Magentic, um gerente escolhe o próximo especialista conforme a investigação avança. A escolha depende de quem deve controlar o processo.

## Comparar delegação e revisão

No Group Chat, compare `APPROVED` com `NOT APPROVED`. Só a aprovação explícita do revisor libera o último rascunho. O limite de turnos impede que a revisão se prolongue indefinidamente.

### Teste de referência

Abra [DeliveryGroupChatTests.cs](../../tests/Northwind.Infrastructure.Tests/DeliveryGroupChatTests.cs) na versão atual ou execute o teste na branch da aula a partir da raiz do clone.

```powershell
git switch 09-multi-agent-systems
dotnet test Northwind.sln --filter "FullyQualifiedName~DeliveryGroupChatTests"
```

## Exercício

Verifique o teste em que o próprio autor tenta aprovar. Depois compare os três padrões pelo número de chamadas, pelos fatos usados e pela condição de término.

[← Workflows](08-workflows.md) · [Provider independence →](10-provider-independence.md)
