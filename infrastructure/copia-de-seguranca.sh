#!/bin/sh
# Copia a base de dados e os ficheiros para a pasta indicada. O .env guarda-se à parte.
set -eu
cd "$(dirname "$0")/.."
target="${1:?Uso: $0 pasta-de-destino}/$(date +%Y-%m-%d-%H%M)"
mkdir -p "$target"
docker compose exec -T postgres pg_dump -U amn -Fc amn > "$target/base-de-dados.dump"
docker compose exec -T web tar -C /data/storage -cf - . > "$target/ficheiros.tar"
echo "Cópia em $target"
