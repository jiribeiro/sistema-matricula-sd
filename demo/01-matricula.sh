#!/bin/sh
. "$(dirname "$0")/_lib.sh"

titulo "Financeiro com o gateway em 5 s (para ver a matrícula esperando o pagamento)"
GATEWAY_LATENCIA_MS=5000 docker compose up -d financeiro
esperar_log financeiro "latência 5000ms"
esperar_conexoes_antigas

TURMA="FELIZ-$(agora)"
criar_turma "$TURMA" 10

titulo "POST /matriculas"
curl -s -i -X POST "$API/matriculas" -H "Content-Type: application/json" \
  -d "{\"alunoId\":\"aluno-1\",\"turmaId\":\"$TURMA\"}" | grep -E "HTTP/|Location|\{" | tee /tmp/resposta.txt
ID=$(sed -n 's/.*"id":"\([^"]*\)".*/\1/p' /tmp/resposta.txt)

titulo "GET logo em seguida (ainda em andamento)"
mostrar "$ID"

esperar_estado_final "$ID"
titulo "GET depois de alguns segundos"
mostrar "$ID"

sleep 2
titulo "Linha do tempo nos 3 serviços"
linha_do_tempo "$ID"

titulo "Voltando o Financeiro ao normal"
docker compose up -d financeiro
