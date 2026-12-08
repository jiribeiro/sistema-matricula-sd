#!/bin/sh
. "$(dirname "$0")/_lib.sh"

titulo "Financeiro com GATEWAY_LATENCIA_MS=20000 (prazo da matrícula: 15s)"
GATEWAY_LATENCIA_MS=20000 docker compose up -d financeiro
esperar_log financeiro "latência 20000ms"
esperar_conexoes_antigas

TURMA="F7-$(agora)"
criar_turma "$TURMA" 10
ID=$(matricular aluno-f7 "$TURMA")
echo "matrícula $ID"

esperar_log financeiro "$ID cobrança .* ESTORNADA" 60

titulo "Resultado"
mostrar "$ID"
echo "vagas disponíveis em $TURMA: $(sql turmas "select vagas_disponiveis from turmas where id='$TURMA'") de 10"
sqlv financeiro "select id, matricula_id, estado from cobrancas where matricula_id='$ID'"

titulo "Linha do tempo"
linha_do_tempo "$ID"

titulo "Voltando o Financeiro ao normal"
docker compose up -d financeiro
