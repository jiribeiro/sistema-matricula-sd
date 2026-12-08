#!/bin/sh
. "$(dirname "$0")/_lib.sh"

TURMA="F3-$(agora)"
criar_turma "$TURMA" 10
MAT="mat-f3-$(agora)"
MSG_ID=$(cat /proc/sys/kernel/random/uuid 2>/dev/null || python -c "import uuid;print(uuid.uuid4())")

MENSAGEM="{\"messageId\":\"$MSG_ID\",\"correlationId\":\"$MAT\",\"type\":\"ReservarVaga\",\"version\":1,\"occurredAt\":\"$(date -u +%Y-%m-%dT%H:%M:%SZ)\",\"payload\":{\"matriculaId\":\"$MAT\",\"alunoId\":\"aluno-f3\",\"turmaId\":\"$TURMA\"}}"

titulo "Enviando a mesma mensagem 5 vezes (messageId $MSG_ID)"
for i in 1 2 3 4 5; do
  aws_local sqs send-message --queue-url "$FILAS/turmas" --message-body "$MENSAGEM" >/dev/null
  echo "enviada $i"
done
sleep 5

titulo "Resultado"
echo "vagas disponíveis em $TURMA: $(sql turmas "select vagas_disponiveis from turmas where id='$TURMA'") de 10"
sqlv turmas "select matricula_id, estado from reservas where turma_id='$TURMA'"
sqlv turmas "select message_id, tipo, processada_em from mensagens_processadas where message_id='$MSG_ID'"

titulo "Log do Turmas"
logs_turmas | grep "$MAT"
