# Contratos das mensagens

Todas as mensagens usam o mesmo envelope ([envelope.json](envelope.json)):
`messageId`, `correlationId`, `type`, `version`, `occurredAt`, `payload`.
O schema de cada `payload` está em [mensagens/](mensagens/), um arquivo por tipo.

| Mensagem | Tipo | Produtor | Destino | Consumidor(es) |
|---|---|---|---|---|
| `ReservarVaga` | comando | Matrícula | fila `turmas` | Turmas |
| `CobrarTaxa` | comando | Matrícula | fila `financeiro` | Financeiro |
| `EstornarCobranca` | comando (compensação) | Matrícula | fila `financeiro` | Financeiro |
| `VagaReservada` | resposta | Turmas | fila `matricula` | Matrícula |
| `VagaRecusada` | resposta | Turmas | fila `matricula` | Matrícula |
| `CobrancaAprovada` | resposta | Financeiro | fila `matricula` | Matrícula |
| `CobrancaRecusada` | resposta | Financeiro | fila `matricula` | Matrícula |
| `MatriculaConfirmada` | evento | Matrícula | tópico SNS `matricula-eventos` | Turmas, Financeiro |
| `MatriculaCancelada` | evento | Matrícula | tópico SNS `matricula-eventos` | Turmas, Financeiro |

Regras:

- `correlationId` é sempre o `matriculaId`: permite seguir uma matrícula pelos logs de todos os serviços.
- `messageId` é gerado uma vez, quando a mensagem é gravada na outbox, e não muda em reenvios.
- Comandos vão direto para a fila do destinatário. Eventos vão para o tópico, e quem publica não sabe quem assina.
- Mensagens que não seguem o contrato não são apagadas pelo consumidor: depois de 3 recebimentos vão para a DLQ da fila.
