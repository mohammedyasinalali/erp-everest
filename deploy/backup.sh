#!/bin/sh
# Database + uploaded files backups, and the restore test that proves them (R10-04).
# Runs inside the "backup" container (postgres image).
#   backup.sh schedule        — once a day at BACKUP_TIME_UTC: back up, then restore-test that backup (the default)
#   backup.sh now             — back up immediately (used by deploy.sh before updates)
#   backup.sh verify [dump]   — restore a backup into a separate database and check it; the newest one by default
# Every run is written to the backup_runs table, so the app shows when each last succeeded.
set -eu
# Backups contain personal data and password hashes: readable by root only.
umask 077

BACKUP_DIR="${BACKUP_DIR:-/backups}"
FILES_DIR="${FILES_DIR:-/data/files}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
AT="${BACKUP_TIME_UTC:-23:30}"
# The restore test never touches the live database: it works in this one and drops it afterwards.
TEST_DB="${RESTORE_TEST_DB:-everest_restore_test}"

log() { echo "$(date -u '+%Y-%m-%d %H:%M:%S') backup: $*"; }

# Checked before anything else, in every mode: the test database is created and DROPPED by this script, so it
# must never be the live one.
if [ "$TEST_DB" = "${PGDATABASE:-}" ] || [ -z "$TEST_DB" ]; then
  log "RESTORE_TEST_DB must be set and must not be the live database ($TEST_DB): nothing done"
  exit 2
fi
now_utc() { date -u '+%Y-%m-%d %H:%M:%S+00'; }

# record <Backup|RestoreTest> <true|false> <started> <file> <detail>
# Best effort: the table is missing before the app's first start, and a backup must not fail for that.
record() {
  psql -q -v ON_ERROR_STOP=1 -v kind="$1" -v ok="$2" -v started="$3" -v file="$4" -v detail="$5" > /dev/null 2>&1 <<'SQL' || log "could not record the run in backup_runs"
INSERT INTO backup_runs (id, kind, started_at, finished_at, succeeded, file_name, detail, created_at, updated_at)
VALUES (gen_random_uuid(), :'kind', :'started', now(), :'ok', nullif(:'file', ''), nullif(left(:'detail', 2000), ''), now(), now());
SQL
}

backup_now() {
  stamp=$(date -u +%Y%m%d-%H%M%S)
  mkdir -p "$BACKUP_DIR"

  # Database: custom format (compressed, restorable table by table). Written to a temp name and
  # renamed only when complete, so a half-written file never looks like a good backup.
  # It holds the data, the indexes and the accounts with their positions (permissions).
  pg_dump --format=custom --no-owner --file="$BACKUP_DIR/.db-$stamp.tmp"
  pg_restore --list "$BACKUP_DIR/.db-$stamp.tmp" > /dev/null   # fails if the dump is unreadable
  mv "$BACKUP_DIR/.db-$stamp.tmp" "$BACKUP_DIR/db-$stamp.dump"

  # Uploaded files (receipts, documents).
  tar -czf "$BACKUP_DIR/.files-$stamp.tmp" -C "$FILES_DIR" .
  mv "$BACKUP_DIR/.files-$stamp.tmp" "$BACKUP_DIR/files-$stamp.tar.gz"

  # Drop backups older than KEEP_DAYS days.
  find "$BACKUP_DIR" -maxdepth 1 \( -name 'db-*.dump' -o -name 'files-*.tar.gz' \) -mtime +"$KEEP_DAYS" -delete

  log "done: db-$stamp.dump ($(du -h "$BACKUP_DIR/db-$stamp.dump" | cut -f1)), files-$stamp.tar.gz ($(du -h "$BACKUP_DIR/files-$stamp.tar.gz" | cut -f1))"
}

# One value from the restored copy.
test_sql() { psql -d "$TEST_DB" -At -v ON_ERROR_STOP=1 -c "$1"; }

# Restores one backup into TEST_DB and checks what the acceptance test of R10-04 asks for: the accounts and their
# positions, the treasury's balances and closings, and that every uploaded file the data points to is in the files
# archive, with one document read back in full. Prints one line of what it found; fails with the reason otherwise.
verify_dump() {
  dump="$1"
  work="$2"
  [ -f "$dump" ] || { echo "backup not found: $dump"; return 1; }
  files="$(dirname "$dump")/$(basename "$dump" .dump | sed 's/^db-/files-/').tar.gz"
  [ -f "$files" ] || { echo "no files archive next to $(basename "$dump")"; return 1; }

  dropdb --if-exists --force "$TEST_DB" 2> /dev/null
  createdb "$TEST_DB"
  pg_restore -d "$TEST_DB" --no-owner --exit-on-error "$dump"

  accounts=$(test_sql "SELECT count(*) FROM users WHERE is_active AND position IS NOT NULL")
  [ "$accounts" -ge 1 ] || { echo "no active account with a position in the restored copy"; return 1; }
  migrations=$(test_sql 'SELECT count(*) FROM "__EFMigrationsHistory"')
  locations=$(test_sql "SELECT count(*) FROM cash_locations")
  # The balances are worked out from the restored movements, as the app does: this fails if they can't be.
  balance=$(test_sql "SELECT coalesce(sum(CASE WHEN to_id IS NOT NULL THEN amount ELSE 0 END) - sum(CASE WHEN from_id IS NOT NULL THEN amount ELSE 0 END), 0) FROM cash_movements WHERE status = 'Posted'")
  movements=$(test_sql "SELECT count(*) FROM cash_movements")
  closes=$(test_sql "SELECT count(*) FROM treasury_closes")

  # Every file the data points to must be in the archive.
  tar -tzf "$files" | sed 's|^\./||' | sort > "$work/in-archive"
  test_sql "SELECT storage_key FROM stored_files" | sort > "$work/in-data"
  missing=$(comm -23 "$work/in-data" "$work/in-archive" | wc -l | tr -d ' ')
  total=$(wc -l < "$work/in-data" | tr -d ' ')
  [ "$missing" -eq 0 ] || { echo "$missing of $total uploaded files are missing from $(basename "$files")"; return 1; }

  # One linked document is read back whole: the newest version that has a file.
  document="none"
  row=$(test_sql "SELECT f.storage_key || '|' || f.size_bytes FROM document_versions v JOIN stored_files f ON f.id = v.file_id ORDER BY v.created_at DESC LIMIT 1")
  if [ -n "$row" ]; then
    key=${row%|*}
    size=${row##*|}
    tar -xzf "$files" -C "$work" "./$key"
    got=$(wc -c < "$work/$key" | tr -d ' ')
    [ "$got" = "$size" ] || { echo "document file $key is $got bytes in the archive, $size in the data"; return 1; }
    document="read"
  fi

  echo "accounts=$accounts migrations=$migrations locations=$locations movements=$movements net=$balance closes=$closes files=$total/$total document=$document"
}

verify() {
  dump="${1:-$(ls -t "$BACKUP_DIR"/db-*.dump 2>/dev/null | head -1)}"
  [ -n "$dump" ] || { log "no backup to test"; return 1; }
  started=$(now_utc)
  status=0
  work=$(mktemp -d)
  # In its own process, so one failing step stops the test, and the cleanup below always runs.
  result=$(sh "$0" _verify "$dump" "$work" 2>&1) || status=$?
  dropdb --if-exists --force "$TEST_DB" > /dev/null 2>&1 || true
  rm -rf "$work"
  detail=$(echo "$result" | tail -3 | tr '\n' ' ')
  if [ "$status" -eq 0 ]; then
    record RestoreTest true "$started" "$(basename "$dump")" "$detail"
    log "restore test passed for $(basename "$dump"): $detail"
  else
    record RestoreTest false "$started" "$(basename "$dump")" "$detail"
    log "RESTORE TEST FAILED for $(basename "$dump"): $detail"
    return 1
  fi
}

case "${1:-schedule}" in
  now)
    started=$(now_utc)
    status=0
    # In its own process, so a failing step stops it there.
    result=$(sh "$0" _backup 2>&1) || status=$?
    echo "$result"
    newest=$(ls -t "$BACKUP_DIR"/db-*.dump 2>/dev/null | head -1)
    if [ "$status" -eq 0 ]; then
      record Backup true "$started" "$(basename "$newest")" "$(echo "$result" | tail -1 | sed 's/^.*backup: //')"
    else
      record Backup false "$started" "" "$(echo "$result" | tail -3 | tr '\n' ' ')"
      exit 1
    fi
    ;;
  verify)
    verify "${2:-}"
    ;;
  _backup)
    backup_now
    ;;
  _verify)
    verify_dump "$2" "$3"
    ;;
  schedule)
    log "daily backups at $AT UTC, keeping $KEEP_DAYS days; each one is restore-tested in $TEST_DB"
    last=""
    while true; do
      today=$(date -u +%Y-%m-%d)
      if [ "$(date -u +%H:%M)" = "$AT" ] && [ "$last" != "$today" ]; then
        # Each step in its own process, so a failure inside stops that step.
        if sh "$0" now; then
          last="$today"
          sh "$0" verify || log "the backup was made, but its restore test failed"
        else
          log "FAILED, will retry in a minute"
        fi
      fi
      sleep 30
    done
    ;;
  *)
    echo "usage: backup.sh [schedule|now|verify [dump]]" >&2
    exit 2
    ;;
esac
