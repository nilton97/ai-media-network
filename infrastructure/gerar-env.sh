#!/bin/sh
# Cria o .env com segredos aleatórios. Uso: infrastructure/gerar-env.sh o-teu-email@exemplo.pt
set -eu
cd "$(dirname "$0")/.."
[ -n "${1:-}" ] || { echo "Uso: $0 email-do-administrador" >&2; exit 1; }
[ ! -e .env ] || { echo "Já existe um .env. Não foi alterado." >&2; exit 1; }
umask 077
sed -e "s|^ADMIN_EMAIL=.*|ADMIN_EMAIL=$1|" \
    -e "s|^ADMIN_PASSWORD=.*|ADMIN_PASSWORD=$(openssl rand -hex 10)|" \
    -e "s|^POSTGRES_PASSWORD=.*|POSTGRES_PASSWORD=$(openssl rand -hex 24)|" \
    -e "s|^RABBIT_PASSWORD=.*|RABBIT_PASSWORD=$(openssl rand -hex 24)|" \
    -e "s|^ENCRYPTION_KEY=.*|ENCRYPTION_KEY=$(openssl rand -base64 32)|" \
    -e "s|^API_KEY=.*|API_KEY=$(openssl rand -hex 24)|" \
    -e "s|^INFERENCE_KEY=.*|INFERENCE_KEY=$(openssl rand -hex 24)|" .env.example > .env
echo "Criado o .env. A palavra-passe do primeiro acesso está em ADMIN_PASSWORD."
