#!/bin/sh
# Database + uploaded files backups. Runs inside the "backup" container (postgres image).
#   backup.sh schedule   — wait and back up once a day at BACKUP_TIME_UTC (the container's default)
#   backup.sh now        — back up immediately (used by deploy.sh before updates)
set -eu
# Backups contain personal data and password hashes: readable by root only.
umask 077

BACKUP_DIR=/backups
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
AT="${BACKUP_TIME_UTC:-23:30}"

log() { echo "$(date -u '+%Y-%m-%d %H:%M:%S') backup: $*"; }

backup_now() {
  stamp=$(date -u +%Y%m%d-%H%M%S)
  mkdir -p "$BACKUP_DIR"

  # Database: custom format (compressed, restorable table by table). Written to a temp name and
  # renamed only when complete, so a half-written file never looks like a good backup.
  pg_dump --format=custom --no-owner --file="$BACKUP_DIR/.db-$stamp.tmp"
  pg_restore --list "$BACKUP_DIR/.db-$stamp.tmp" > /dev/null   # fails if the dump is unreadable
  mv "$BACKUP_DIR/.db-$stamp.tmp" "$BACKUP_DIR/db-$stamp.dump"

  # Uploaded files (receipts, documents).
  tar -czf "$BACKUP_DIR/.files-$stamp.tmp" -C /data/files .
  mv "$BACKUP_DIR/.files-$stamp.tmp" "$BACKUP_DIR/files-$stamp.tar.gz"

  # Drop backups older than KEEP_DAYS days.
  find "$BACKUP_DIR" -maxdepth 1 \( -name 'db-*.dump' -o -name 'files-*.tar.gz' \) -mtime +"$KEEP_DAYS" -delete

  log "done: db-$stamp.dump ($(du -h "$BACKUP_DIR/db-$stamp.dump" | cut -f1)), files-$stamp.tar.gz ($(du -h "$BACKUP_DIR/files-$stamp.tar.gz" | cut -f1))"
}

case "${1:-schedule}" in
  now)
    backup_now
    ;;
  schedule)
    log "daily backups at $AT UTC, keeping $KEEP_DAYS days"
    last=""
    while true; do
      today=$(date -u +%Y-%m-%d)
      if [ "$(date -u +%H:%M)" = "$AT" ] && [ "$last" != "$today" ]; then
        if backup_now; then last="$today"; else log "FAILED, will retry in a minute"; fi
      fi
      sleep 30
    done
    ;;
  *)
    echo "usage: backup.sh [schedule|now]" >&2
    exit 2
    ;;
esac
