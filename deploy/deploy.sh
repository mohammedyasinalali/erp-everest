#!/bin/sh
# Install or update Everest on the server. Run from the deploy folder: ./deploy.sh
# Pulls the latest code, backs up first (when already running), rebuilds and restarts.
set -eu
cd "$(dirname "$0")"

[ -f .env ] || { echo "Missing deploy/.env — copy .env.example to .env and fill it in." >&2; exit 1; }

if [ "${SKIP_PULL:-}" != "1" ]; then
  echo "Getting the latest code…"
  git -C .. pull --ff-only
fi

if docker compose ps --status running --services 2>/dev/null | grep -qx db; then
  echo "Backing up before the update…"
  docker compose run --rm backup now
fi

echo "Building…"
docker compose build --pull

echo "Starting…"
docker compose up -d --wait

docker image prune -f > /dev/null
echo "Done. Status:"
docker compose ps
