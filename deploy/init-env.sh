#!/usr/bin/env bash
# Creates deploy/.env with fresh random passwords and keys. Run once.
set -euo pipefail
cd "$(dirname "$0")"

if [[ -f .env ]]; then
    echo ".env already exists. Not touching it: changing these values would lock you out of the data." >&2
    exit 1
fi

random() { openssl rand -base64 48 | tr -d '/+=\n' | cut -c1-"$1"; }

cp .env.example .env
sed -i \
    -e "s|^DB_PASSWORD=generated|DB_PASSWORD=Db-$(random 32)|" \
    -e "s|^JWT_SIGNING_KEY=generated|JWT_SIGNING_KEY=$(random 64)|" \
    -e "s|^CUSTOMER_JWT_SIGNING_KEY=generated|CUSTOMER_JWT_SIGNING_KEY=$(random 64)|" \
    -e "s|^ASSISTANT_IP_SALT=generated|ASSISTANT_IP_SALT=$(random 40)|" \
    .env

ip=$(curl -fsS -4 --max-time 5 https://api.ipify.org 2>/dev/null || hostname -I | awk '{print $1}')
sed -i "s|^SITE_URL=http://YOUR_SERVER_IP|SITE_URL=http://$ip|" .env
chmod 600 .env
mkdir -p secrets

echo "Created deploy/.env (site address: http://$ip)."
echo "Now fill in ADMIN_EMAIL and ADMIN_PASSWORD:  nano .env"
echo "And copy the ImageSharp licence to:          deploy/secrets/sixlabors.lic"
