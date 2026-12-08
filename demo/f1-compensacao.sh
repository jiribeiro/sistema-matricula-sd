#!/bin/sh
. "$(dirname "$0")/_lib.sh"

titulo "Financeiro com GATEWAY_TAXA_FALHA=1 (100%) e 10 s de latência"
GATEWAY_TAXA_FALHA=1 GATEWAY_LATENCIA_MS=10000 docker compose up -d financeiro
esperar_log financeiro "latência 10000ms, taxa de falha 100%"
esperar_conexoes_antigas

TURMA="F1-$(agora)"
criar_turma "$TURMA" 10

ID=$(matricular aluno-f1 "$TURMA")
echo "matrícula $ID"
esperar_estado_final "$ID"

titulo "Resultado"
mostrar "$ID"
echo "vagas disponíveis em $TURMA: $(sql turmas "select vagas_disponiveis from turmas where id='$TURMA'") de 10"
sqlv turmas "select matricula_id, estado from reservas where matricula_id='$ID'"
sqlv financeiro "select id, matricula_id, estado from cobrancas where matricula_id='$ID'"
sqlv financeiro "select matricula_id, situacao, s3_key from comprovantes where matricula_id='$ID'"
echo "Comprovante enviado ao aluno:"
aws_local s3 cp "s3://matricula-comprovantes/comprovantes/$ID-cancelada.txt" -
echo

titulo "Linha do tempo"
linha_do_tempo "$ID"

titulo "Voltando o Financeiro ao normal"
docker compose up -d financeiro
