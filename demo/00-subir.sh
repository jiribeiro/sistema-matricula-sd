#!/bin/sh
. "$(dirname "$0")/_lib.sh"

docker compose up -d --build
echo "Aguardando a API..."
until curl -s "$API/health" >/dev/null 2>&1; do sleep 1; done
docker compose ps
echo
echo "Logs ao vivo:  docker compose logs -f matricula turmas financeiro"
