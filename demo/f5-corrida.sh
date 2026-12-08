#!/bin/sh
. "$(dirname "$0")/_lib.sh"

titulo "3 réplicas do Turmas e do Financeiro"
docker compose up -d --scale financeiro=3 --scale turmas-replica=2
sleep 8

TURMA="F5-$(agora)"
criar_turma "$TURMA" 10

titulo "Disparando 100 POST /matriculas ao mesmo tempo"
for i in $(seq 1 100); do
  matricular "aluno-$i" "$TURMA" >/dev/null &
done
wait
echo "100 pedidos aceitos (202)"

echo "Aguardando todas terminarem..."
i=0
while [ "$i" -lt 90 ]; do
  PENDENTES=$(sql matricula "select count(*) from matriculas where turma_id='$TURMA' and estado like 'AGUARDANDO%'")
  [ "$PENDENTES" = "0" ] && break
  sleep 1; i=$((i + 1))
done

titulo "Resultado"
sqlv matricula "select estado, motivo_cancelamento, count(*) from matriculas where turma_id='$TURMA' group by 1, 2 order by 1"
sqlv turmas "select id, vagas_totais, vagas_disponiveis from turmas where id='$TURMA'"
sqlv turmas "select estado, count(*) from reservas where turma_id='$TURMA' group by 1"

titulo "Reservas feitas por cada réplica do Turmas"
logs_turmas | grep "RESERVADA em $TURMA" | sed 's/.*\[turmas \([^]]*\)\].*/\1/' | sort | uniq -c

titulo "Voltando ao normal (Turmas com 1 cópia, Financeiro com 2)"
docker compose up -d
