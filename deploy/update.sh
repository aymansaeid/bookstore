#!/usr/bin/env bash
# Puts the latest code from GitHub live: backup first, then rebuild and restart.
set -euo pipefail
cd "$(dirname "$0")"

echo "== Backup before updating"
docker compose exec -T backup backup.sh now

echo "== Latest code"
git -C .. pull --ff-only

echo "== Build and restart (the database updates itself before the API starts)"
docker compose up -d --build --remove-orphans
docker image prune -f >/dev/null

sleep 20
docker compose ps
echo
curl -fsS -o /dev/null -w "Site answers: HTTP %{http_code}\n" http://127.0.0.1/ || echo "WARNING: the site doesn't answer. Check: docker compose logs api"
