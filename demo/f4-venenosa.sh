#!/bin/sh
. "$(dirname "$0")/_lib.sh"

ANTES=$(fila turmas-dlq | awk '{print $1}')

titulo "Publicando payload inválido na fila turmas"
aws_local sqs send-message --queue-url "$FILAS/turmas" --message-body '{"isto":"não é um envelope válido"}' >/dev/null

titulo "Uma matrícula normal ao mesmo tempo"
TURMA="F4-$(agora)"
criar_turma "$TURMA" 10
ID=$(matricular aluno-f4 "$TURMA")
esperar_estado_final "$ID"
echo "$ID -> $(estado_de "$ID")"

titulo "Aguardando a mensagem venenosa ir para a DLQ (~1min30s)"
i=0
while [ "$i" -lt 150 ]; do
  AGORA=$(fila turmas-dlq | awk '{print $1}')
  [ "$AGORA" -gt "$ANTES" ] && break
  sleep 5; i=$((i + 5))
done

titulo "Resultado"
echo "turmas-dlq: $ANTES -> $AGORA mensagem(ns)"
echo "fila turmas (visíveis / em processamento): $(fila turmas)"
logs_turmas | grep "falha ao processar" | tail -3
echo
echo "Conteúdo da DLQ:"
aws_local sqs receive-message --queue-url "$FILAS/turmas-dlq" --visibility-timeout 0 \
  --max-number-of-messages 10 --query 'Messages[].Body' --output text
