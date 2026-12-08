#!/bin/sh
cd "$(dirname "$0")/.." || exit 1

export COMPOSE_PROFILES=servicos

API=${API:-http://localhost:8080}
FILAS=http://ministack:4566/000000000000
TOPICO=arn:aws:sns:us-east-1:000000000000:matricula-eventos

titulo() {
  sleep "${PAUSA:-4}"
  printf '\n\033[1m==== %s\033[0m\n' "$*"
}

aws_local() { MSYS_NO_PATHCONV=1 docker compose run --rm --no-deps -T --entrypoint aws init "$@"; }

sql()  { docker compose exec -T "db-$1" psql -U "$1" -d "$1" -tA -c "$2"; }
sqlv() { docker compose exec -T "db-$1" psql -U "$1" -d "$1" -c "$2"; }

criar_turma() {
  sql turmas "INSERT INTO turmas (id, nome, vagas_totais, vagas_disponiveis) VALUES ('$1', 'Turma de demonstração', $2, $2)" >/dev/null
  echo "turma $1 criada com $2 vagas"
}

matricular() {
  curl -s -X POST "$API/matriculas" -H "Content-Type: application/json" \
    -d "{\"alunoId\":\"$1\",\"turmaId\":\"$2\"}" | sed -n 's/.*"id":"\([^"]*\)".*/\1/p'
}

estado_de() { curl -s "$API/matriculas/$1" | sed -n 's/.*"estado":"\([^"]*\)".*/\1/p'; }
mostrar()   { curl -s "$API/matriculas/$1"; echo; }

esperar_estado_final() {
  i=0
  while [ "$i" -lt "${2:-60}" ]; do
    case "$(estado_de "$1")" in CONFIRMADA|CANCELADA) return 0 ;; esac
    sleep 1; i=$((i + 1))
  done
  echo "(tempo esgotado esperando $1)"
  return 1
}

esperar_log() {
  i=0
  while [ "$i" -lt "${3:-60}" ]; do
    docker compose logs --no-log-prefix "$1" 2>/dev/null | grep -q "$2" && return 0
    sleep 1; i=$((i + 1))
  done
  echo "(tempo esgotado esperando '$2' no log de $1)"
  return 1
}

linha_do_tempo() {
  docker compose logs --no-log-prefix matricula turmas turmas-replica financeiro 2>/dev/null | grep "$1" | sort
}

fila() {
  aws_local sqs get-queue-attributes --queue-url "$FILAS/$1" \
    --attribute-names ApproximateNumberOfMessages ApproximateNumberOfMessagesNotVisible \
    --query 'Attributes.[ApproximateNumberOfMessages,ApproximateNumberOfMessagesNotVisible]' --output text
}

agora() { date +%H%M%S; }

esperar_conexoes_antigas() {
  echo "Aguardando 21s para as conexões antigas com a fila expirarem..."
  sleep 21
}

logs_turmas() { docker compose logs --no-log-prefix turmas turmas-replica 2>/dev/null; }
