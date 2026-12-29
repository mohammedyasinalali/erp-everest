#!/bin/sh
# Database + uploaded files backups, and the restore test that proves them (R10-04).
# Runs inside the "backup" container (postgres image).
#   backup.sh schedule        — once a day at BACKUP_TIME_UTC: back up, then restore-test that backup (the default)
#   backup.sh now             — back up immediately (used by deploy.sh before updates)
#   backup.sh verify [dump]   — restore a backup into a separate database and check it; the newest one by default
#   backup.sh offsite [dump]  — encrypt a backup and send it off the server, when that is set up; the newest by default
#   backup.sh fetch [stamp]   — bring a backup back from off the server and open it with the private key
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
# The copy off the server: on when OFFSITE_S3_BUCKET is set (deploy/README.md says how). Copies older than
# OFFSITE_KEEP_DAYS are removed there; 0 leaves that to the storage's own rule.
OFFSITE_KEEP_DAYS="${OFFSITE_KEEP_DAYS:-30}"
# Only "fetch" needs the private key, and it isn't kept on this server: it is handed in for that one run.
OFFSITE_KEY_FILE=/run/offsite.key
# Where "fetch" puts what it brought back: apart from the server's own backups, and not thinned out with them.
FETCH_DIR="$BACKUP_DIR/from-offsite"

log() { echo "$(date -u '+%Y-%m-%d %H:%M:%S') backup: $*"; }

# Checked before anything else, in every mode: the test database is created and DROPPED by this script, so it
# must never be the live one.
if [ "$TEST_DB" = "${PGDATABASE:-}" ] || [ -z "$TEST_DB" ]; then
  log "RESTORE_TEST_DB must be set and must not be the live database ($TEST_DB): nothing done"
  exit 2
fi
now_utc() { date -u '+%Y-%m-%d %H:%M:%S+00'; }

# record <Backup|RestoreTest|OffsiteCopy> <true|false> <started> <file> <detail>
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
  # A backup that "fetch" brought back says so: this is the proof that the copy off the server restores.
  case "$dump" in "$FETCH_DIR"/*) from="from the copy off the server: " ;; *) from="" ;; esac
  detail="$from$(echo "$result" | tail -3 | tr '\n' ' ')"
  if [ "$status" -eq 0 ]; then
    record RestoreTest true "$started" "$(basename "$dump")" "$detail"
    log "restore test passed for $(basename "$dump"): $detail"
  else
    record RestoreTest false "$started" "$(basename "$dump")" "$detail"
    log "RESTORE TEST FAILED for $(basename "$dump"): $detail"
    return 1
  fi
}

# Points rclone at the storage. Fails naming the first setting that is missing; "$@" adds what one mode needs.
offsite_env() {
  for name in OFFSITE_S3_BUCKET OFFSITE_S3_ENDPOINT OFFSITE_S3_ACCESS_KEY OFFSITE_S3_SECRET_KEY "$@"; do
    eval "value=\${$name:-}"
    [ -n "$value" ] || { echo "$name is not set in deploy/.env"; return 1; }
  done
  export RCLONE_CONFIG_OFFSITE_TYPE=s3
  export RCLONE_CONFIG_OFFSITE_PROVIDER=Other
  export RCLONE_CONFIG_OFFSITE_ENDPOINT="$OFFSITE_S3_ENDPOINT"
  export RCLONE_CONFIG_OFFSITE_REGION="${OFFSITE_S3_REGION:-}"
  export RCLONE_CONFIG_OFFSITE_ACCESS_KEY_ID="$OFFSITE_S3_ACCESS_KEY"
  export RCLONE_CONFIG_OFFSITE_SECRET_ACCESS_KEY="$OFFSITE_S3_SECRET_KEY"
  # The key is limited to this one bucket: it can't list or create buckets, and doesn't need to.
  export RCLONE_CONFIG_OFFSITE_NO_CHECK_BUCKET=true
  REMOTE="offsite:$OFFSITE_S3_BUCKET/everest"
}

# A work folder next to the backups, where the room is. A run that was cut short may have left one: gone after a day.
work_dir() {
  mkdir -p "$BACKUP_DIR"
  find "$BACKUP_DIR" -maxdepth 1 -name '.work-*' -mtime +0 -exec rm -rf {} +
  mktemp -d "$BACKUP_DIR/.work-XXXXXX"
}

# Encrypts one backup (the dump and its files archive) and sends both off the server, checks that what is stored there
# is what was sent, then removes the copies older than OFFSITE_KEEP_DAYS. Prints one line of what it did; fails with
# the reason otherwise.
offsite_copy() {
  dump="$1"
  work="$2"
  offsite_env OFFSITE_AGE_RECIPIENT
  case "$OFFSITE_KEEP_DAYS" in '' | *[!0-9]*) echo "OFFSITE_KEEP_DAYS must be a whole number of days"; return 1 ;; esac
  [ -f "$dump" ] || { echo "backup not found: $dump"; return 1; }
  files="$(dirname "$dump")/$(basename "$dump" .dump | sed 's/^db-/files-/').tar.gz"
  [ -f "$files" ] || { echo "no files archive next to $(basename "$dump")"; return 1; }

  # Encrypted to a public key before it leaves: neither the storage provider nor anyone who gets this server's
  # settings can read it. Only the private key opens it, and that is kept somewhere else.
  mkdir "$work/send"
  sent=""
  for f in "$dump" "$files"; do
    out="$work/send/$(basename "$f").age"
    age -r "$OFFSITE_AGE_RECIPIENT" -o "$out" "$f"
    sent="$sent${sent:+, }$(basename "$out") ($(du -h "$out" | cut -f1))"
  done
  rclone -q copy "$work/send" "$REMOTE"
  # What is stored there must be what was sent: the same sizes and checksums.
  rclone -q check "$work/send" "$REMOTE" --one-way

  # Older copies go by the day in their name, so it doesn't matter what the storage calls a file's time.
  removed=0
  stuck=0
  if [ "$OFFSITE_KEEP_DAYS" -gt 0 ]; then
    cutoff=$(date -u -d "@$(($(date -u +%s) - OFFSITE_KEEP_DAYS * 86400))" +%Y%m%d)
    rclone -q lsf --files-only "$REMOTE" > "$work/stored"
    while read -r name; do
      day=$(echo "$name" | sed -n 's/^[a-z]*-\([0-9]\{8\}\)-[0-9]\{6\}\.[a-z.]*\.age$/\1/p')
      if [ -n "$day" ] && [ "$day" -lt "$cutoff" ]; then
        if rclone -q deletefile "$REMOTE/$name" < /dev/null; then removed=$((removed + 1)); else stuck=$((stuck + 1)); fi
      fi
    done < "$work/stored"
  fi
  did="removed $removed older"
  [ "$stuck" -eq 0 ] || did="$did, $stuck more could not be removed (for a key that may not delete, set OFFSITE_KEEP_DAYS=0)"
  echo "sent and checked: $sent; $did"
}

offsite() {
  dump="${1:-$(ls -t "$BACKUP_DIR"/db-*.dump 2>/dev/null | head -1)}"
  [ -n "$dump" ] || { log "no backup to send off the server"; return 1; }
  started=$(now_utc)
  status=0
  work=$(work_dir)
  # In its own process, so one failing step stops it, and the cleanup below always runs.
  result=$(sh "$0" _offsite "$dump" "$work" 2>&1) || status=$?
  rm -rf "$work"
  if [ "$status" -eq 0 ]; then
    detail=$(echo "$result" | tail -1)
    record OffsiteCopy true "$started" "$(basename "$dump")" "$detail"
    log "copy off the server done for $(basename "$dump"): $detail"
  else
    detail=$(echo "$result" | tail -3 | tr '\n' ' ')
    record OffsiteCopy false "$started" "$(basename "$dump")" "$detail"
    log "COPY OFF THE SERVER FAILED for $(basename "$dump"): $detail"
    return 1
  fi
}

# Brings one backup back from the storage and opens it with the private key, into FETCH_DIR: for a new server after
# this one is lost, or to prove that the copy off the server restores (then: backup.sh verify <the dump it names>).
# $1 is a backup's stamp, such as 20261118-233000; the newest one when empty. Prints the dump's path.
fetch_copy() {
  want="$1"
  work="$2"
  offsite_env
  [ -f "$OFFSITE_KEY_FILE" ] || { echo "the private key is not at $OFFSITE_KEY_FILE: hand it in for this run (deploy/README.md)"; return 1; }
  if [ -z "$want" ]; then
    rclone -q lsf --files-only "$REMOTE" > "$work/stored"
    want=$(sed -n 's/^db-\([0-9]\{8\}-[0-9]\{6\}\)\.dump\.age$/\1/p' "$work/stored" | sort | tail -1)
    [ -n "$want" ] || { echo "no backup found at the storage"; return 1; }
  fi
  mkdir -p "$FETCH_DIR"
  for name in "db-$want.dump" "files-$want.tar.gz"; do
    rclone -q copyto "$REMOTE/$name.age" "$work/$name.age"
    age -d -i "$OFFSITE_KEY_FILE" -o "$work/$name" "$work/$name.age"
    rm "$work/$name.age"
    mv "$work/$name" "$FETCH_DIR/$name"
  done
  pg_restore --list "$FETCH_DIR/db-$want.dump" > /dev/null   # fails if what came back is not a readable dump
  echo "$FETCH_DIR/db-$want.dump"
}

fetch() {
  status=0
  work=$(work_dir)
  result=$(sh "$0" _fetch "${1:-}" "$work" 2>&1) || status=$?
  rm -rf "$work"
  if [ "$status" -eq 0 ]; then
    log "brought back from off the server: $(echo "$result" | tail -1) and its files archive"
  else
    log "COULD NOT BRING THE BACKUP BACK: $(echo "$result" | tail -3 | tr '\n' ' ')"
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
  offsite)
    offsite "${2:-}"
    ;;
  _offsite)
    offsite_copy "$2" "$3"
    ;;
  fetch)
    fetch "${2:-}"
    ;;
  _fetch)
    fetch_copy "$2" "$3"
    ;;
  schedule)
    log "daily backups at $AT UTC, keeping $KEEP_DAYS days; each one is restore-tested in $TEST_DB"
    if [ -n "${OFFSITE_S3_BUCKET:-}" ]; then
      log "each one is then encrypted and sent off the server, to $OFFSITE_S3_BUCKET"
    else
      log "NO COPY OFF THE SERVER IS SET UP: if this server is lost, its backups are lost with it (deploy/README.md)"
    fi
    last=""
    while true; do
      today=$(date -u +%Y-%m-%d)
      if [ "$(date -u +%H:%M)" = "$AT" ] && [ "$last" != "$today" ]; then
        # Each step in its own process, so a failure inside stops that step.
        if sh "$0" now; then
          last="$today"
          sh "$0" verify || log "the backup was made, but its restore test failed"
          if [ -n "${OFFSITE_S3_BUCKET:-}" ]; then
            sh "$0" offsite || log "the backup was made, but its copy off the server failed"
          fi
        else
          log "FAILED, will retry in a minute"
        fi
      fi
      sleep 30
    done
    ;;
  *)
    echo "usage: backup.sh [schedule|now|verify [dump]|offsite [dump]|fetch [stamp]]" >&2
    exit 2
    ;;
esac
