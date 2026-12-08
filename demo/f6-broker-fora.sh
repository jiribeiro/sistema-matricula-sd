#!/bin/sh
. "$(dirname "$0")/_lib.sh"

TURMA="F6-$(agora)"
criar_turma "$TURMA" 10

titulo "Parando o MiniStack"
docker compose stop ministack

titulo "Matriculando 3 alunos com o broker fora do ar"
IDS=""
for i in 1 2 3; do
  ID=$(matricular "aluno-f6-$i" "$TURMA")
  echo "$ID -> $(estado_de "$ID")"
  IDS="$IDS $ID"
done
echo "outbox da Matrícula, mensagens esperando: $(sql matricula "select count(*) from outbox where publicada_em is null")"

titulo "Aguardando 30s com o broker fora..."
sleep 30
echo "Últimas linhas de log (os serviços continuam vivos, tentando de novo):"
docker compose logs --no-log-prefix --since 10s matricula turmas | tail -4

titulo "Religando o MiniStack"
docker compose start ministack

for ID in $IDS; do esperar_estado_final "$ID" 90; done

titulo "Resultado"
for ID in $IDS; do echo "$ID -> $(estado_de "$ID")"; done
echo "outbox da Matrícula, mensagens esperando: $(sql matricula "select count(*) from outbox where publicada_em is null")"
echo "vagas disponíveis em $TURMA: $(sql turmas "select vagas_disponiveis from turmas where id='$TURMA'") de 10"
