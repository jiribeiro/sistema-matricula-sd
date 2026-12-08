#!/bin/sh
. "$(dirname "$0")/_lib.sh"

titulo "Preparando: prazo de 120s e gateway com 10s de latência (para dar tempo de matar)"
PRAZO_PAGAMENTO_S=120 docker compose up -d matricula
GATEWAY_LATENCIA_MS=10000 docker compose up -d financeiro
until curl -s "$API/health" >/dev/null 2>&1; do sleep 1; done
esperar_log financeiro "latência 10000ms"
esperar_conexoes_antigas

TURMA="F2-$(agora)"
criar_turma "$TURMA" 10
ID=$(matricular aluno-f2 "$TURMA")
echo "matrícula $ID"

esperar_log financeiro "$ID chamando o gateway"
titulo "docker kill no Financeiro (no meio da chamada ao gateway)"
docker compose kill financeiro
echo "estado agora: $(estado_de "$ID")"
echo "fila financeiro (visíveis / em processamento): $(fila financeiro)"

titulo "Reiniciando o Financeiro (latência normal)"
docker compose up -d financeiro
echo "A mensagem volta para a fila quando o visibility timeout (60s) vencer..."
esperar_estado_final "$ID" 120

titulo "Resultado"
mostrar "$ID"
echo "cobranças desta matrícula (deve ser 1):"
sqlv financeiro "select id, estado, criada_em from cobrancas where matricula_id='$ID'"

titulo "Linha do tempo (o log do contêiner morto se perde; este é o do novo)"
linha_do_tempo "$ID"

titulo "Voltando a Matrícula ao prazo normal"
docker compose up -d matricula
