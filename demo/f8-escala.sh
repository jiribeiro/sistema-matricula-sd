#!/bin/sh
. "$(dirname "$0")/_lib.sh"

titulo "3 réplicas do Turmas e do Financeiro"
docker compose up -d --scale financeiro=3 --scale turmas-replica=2
sleep 8

TURMA="F8-$(agora)"
criar_turma "$TURMA" 100
N=30

titulo "$N matrículas ao mesmo tempo"
for i in $(seq 1 $N); do
  matricular "aluno-f8-$i" "$TURMA" >/dev/null &
done
wait

i=0
while [ "$i" -lt 90 ]; do
  PENDENTES=$(sql matricula "select count(*) from matriculas where turma_id='$TURMA' and estado like 'AGUARDANDO%'")
  [ "$PENDENTES" = "0" ] && break
  sleep 1; i=$((i + 1))
done
sleep 3

IDS=$(sql matricula "select string_agg(quote_literal(id), ',') from matriculas where turma_id='$TURMA'")

titulo "Resultado"
sqlv matricula "select estado, count(*) from matriculas where turma_id='$TURMA' group by 1"
echo "reservas (total / matrículas distintas):"
sqlv turmas "select count(*) as reservas, count(distinct matricula_id) as matriculas from reservas where turma_id='$TURMA'"
echo "cobranças e comprovantes (total / matrículas distintas):"
sqlv financeiro "select 'cobrancas' as tabela, count(*) as total, count(distinct matricula_id) as matriculas from cobrancas where matricula_id in ($IDS)
                 union all
                 select 'comprovantes', count(*), count(distinct matricula_id) from comprovantes where matricula_id in ($IDS)"

titulo "Reservas feitas por cada réplica do Turmas"
logs_turmas | grep "RESERVADA em $TURMA" | sed 's/.*\[turmas \([^]]*\)\].*/\1/' | sort | uniq -c

titulo "Cobranças feitas por cada réplica do Financeiro"
for ID in $(sql matricula "select id from matriculas where turma_id='$TURMA'"); do
  docker compose logs --no-log-prefix financeiro | grep "$ID cobrança .* APROVADA"
done | sed 's/.*\[financeiro \([^]]*\)\].*/\1/' | sort | uniq -c

titulo "Voltando ao normal (Turmas com 1 cópia, Financeiro com 2)"
docker compose up -d
