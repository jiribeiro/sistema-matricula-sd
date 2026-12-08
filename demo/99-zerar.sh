#!/bin/sh
. "$(dirname "$0")/_lib.sh"

docker compose down -v --remove-orphans
sh demo/00-subir.sh
