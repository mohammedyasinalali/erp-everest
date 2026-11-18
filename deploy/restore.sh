#!/bin/sh
# Restore a backup made by backup.sh. Run on the server from the deploy folder:
#   ./restore.sh backups/db-20261118-233000.dump [backups/files-20261118-233000.tar.gz]
# WARNING: replaces the current database (and files, if a files archive is given).
set -eu
cd "$(dirname "$0")"

DB_DUMP="${1:?usage: ./restore.sh <db-*.dump> [files-*.tar.gz]}"
FILES_ARCHIVE="${2:-}"
[ -f "$DB_DUMP" ] || { echo "Not found: $DB_DUMP" >&2; exit 1; }
[ -z "$FILES_ARCHIVE" ] || [ -f "$FILES_ARCHIVE" ] || { echo "Not found: $FILES_ARCHIVE" >&2; exit 1; }

if [ "${RESTORE_CONFIRM:-}" != "yes" ]; then
  printf 'This REPLACES the current data with %s. Type "yes" to continue: ' "$DB_DUMP"
  read -r answer
  [ "$answer" = "yes" ] || { echo "Cancelled."; exit 1; }
fi

echo "Stopping the app…"
docker compose stop web api backup

echo "Restoring the database…"
docker compose exec -T db dropdb -U everest --if-exists --force everest
docker compose exec -T db createdb -U everest everest
docker compose exec -T db pg_restore -U everest -d everest --no-owner --exit-on-error < "$DB_DUMP"

if [ -n "$FILES_ARCHIVE" ]; then
  echo "Restoring uploaded files…"
  docker compose run --rm --no-deps -T --user root --entrypoint sh \
    -v "$(pwd)/$FILES_ARCHIVE:/restore/files.tar.gz:ro" -v everest_files:/data/files-rw \
    backup -c 'rm -rf /data/files-rw/* && tar -xzf /restore/files.tar.gz -C /data/files-rw && chown -R 1654:1654 /data/files-rw'
fi

echo "Starting the app…"
docker compose up -d
echo "Restore complete."
