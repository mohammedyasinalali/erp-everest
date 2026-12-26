#!/bin/sh
# Checks a freshly started stack end to end. Used by CI after `docker compose up`.
# FOR TEST INSTALLS ONLY: it changes the first admin's password to a random one. Don't run it
# against the real server.
set -eu
cd "$(dirname "$0")"

# HTTP_PORT and HTTPS_PORT are the ports the stack was started on, when they aren't 80 and 443.
BASE="${BASE:-https://localhost${HTTPS_PORT:+:$HTTPS_PORT}}"
HOST="${BASE#https://}"
HTTP_BASE="http://${HOST%%:*}${HTTP_PORT:+:$HTTP_PORT}"
JAR="$(mktemp)"
trap 'rm -f "$JAR"' EXIT
curl_() { curl -sS --insecure --noproxy '*' "$@"; }
fail() { echo "FAIL: $*" >&2; exit 1; }
ok() { echo "ok   $*"; }

code=$(curl_ -o /dev/null -w '%{http_code}' "$HTTP_BASE/")
[ "$code" = "308" ] || fail "http should redirect to https (got $code)"; ok "http → https redirect"

curl_ -D - -o /dev/null "$BASE/" | grep -i '^strict-transport-security' > /dev/null || fail "missing HSTS header"; ok "security headers"
curl_ "$BASE/agents" | grep -q '<div id="root">' || fail "app page not served for deep links"; ok "web app"
[ "$(curl_ "$BASE/api/health/ready")" = "Healthy" ] || fail "API not ready"; ok "API + database"

login=$(curl_ -c "$JAR" -D - -o /dev/null -H 'Content-Type: application/json' \
  -d "{\"email\":\"$ADMIN_EMAIL\",\"password\":\"$ADMIN_PASSWORD\"}" "$BASE/api/auth/login")
echo "$login" | grep -q '^HTTP/[0-9.]* 200' || fail "admin login failed"
echo "$login" | grep -i '^set-cookie: everest.auth' | grep -qi 'secure' || fail "auth cookie is not Secure"; ok "admin login (Secure cookie)"

code=$(curl_ -b "$JAR" -o /dev/null -w '%{http_code}' "$BASE/api/agents")
[ "$code" = "403" ] || fail "first admin should have to change the password (got $code)"; ok "first admin must change password"

NEW_PASSWORD="smoke-$(date +%s)-pass1"
code=$(curl_ -b "$JAR" -c "$JAR" -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "{\"currentPassword\":\"$ADMIN_PASSWORD\",\"newPassword\":\"$NEW_PASSWORD\"}" "$BASE/api/auth/change-password")
[ "$code" = "204" ] || fail "password change failed ($code)"

# Management must turn on two-step sign-in before anything else (R11). Do what an authenticator app does.
body=$(curl_ -b "$JAR" "$BASE/api/agents")
echo "$body" | grep -q '"two_factor_setup_required"' || fail "the CEO should have to set up two-step sign-in ($body)"
setup=$(curl_ -b "$JAR" -c "$JAR" -X POST "$BASE/api/auth/two-factor/setup")
key=$(echo "$setup" | sed -n 's/.*"sharedKey":"\([^"]*\)".*/\1/p')
[ -n "$key" ] || fail "no authenticator key ($setup)"
totp=$(perl -MDigest::SHA=hmac_sha1 -e '
  ($k = uc shift) =~ s/[^A-Z2-7]//g;
  $b = join "", map { sprintf "%05b", index("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567", $_) } split //, $k;
  $h = hmac_sha1(pack("NN", 0, int(time / 30)), pack("B*", substr($b, 0, length($b) - length($b) % 8)));
  printf "%06d", (unpack("N", substr($h, ord(substr($h, -1)) & 15, 4)) & 0x7fffffff) % 1000000;' "$key")
code=$(curl_ -b "$JAR" -c "$JAR" -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "{\"code\":\"$totp\"}" "$BASE/api/auth/two-factor/enable")
[ "$code" = "200" ] || fail "turning on two-step sign-in failed ($code)"; ok "CEO set up two-step sign-in"
[ "$(curl_ -b "$JAR" "$BASE/api/agents")" = "[]" ] || fail "expected an empty agents list (no demo data in production)"; ok "password changed, no demo data"

# The fees PDF needs QuestPDF's native library and the bundled fonts inside the image.
uni=$(curl_ -b "$JAR" -H 'Content-Type: application/json' -d '{"name":"Smoke University","country":"Turkey","city":"Istanbul"}' "$BASE/api/universities")
uni_id=$(echo "$uni" | sed -n 's/.*"id":"\([^"]*\)".*/\1/p')
[ -n "$uni_id" ] || fail "could not add a university ($uni)"
code=$(curl_ -b "$JAR" -o /dev/null -w '%{http_code}' -H 'Content-Type: application/json' \
  -d "{\"universityId\":\"$uni_id\",\"name\":\"Computer Engineering\",\"degree\":\"Bachelor\",\"language\":\"English\",\"currency\":\"USD\",\"annualFee\":6500,\"distance\":false,\"evening\":false,\"status\":\"Available\"}" \
  "$BASE/api/programs")
[ "$code" = "201" ] || fail "could not add a program ($code)"
PDF="$(mktemp)"
curl_ -b "$JAR" -o "$PDF" "$BASE/api/programs/pdf?lang=ar"
[ "$(head -c 4 "$PDF")" = "%PDF" ] || fail "fees PDF not generated"; rm -f "$PDF"; ok "fees PDF (Arabic)"

docker compose run --rm -T backup now > /dev/null || fail "backup failed"
# Backups are root-only on the host, so check them from inside the backup container.
latest=$(docker compose run --rm -T --entrypoint sh backup -c 'ls -t /backups/db-*.dump | head -1')
docker compose run --rm -T --entrypoint pg_restore backup --list "$latest" > /dev/null || fail "backup is not restorable"
ok "backup made and readable ($latest)"

# The restore test (R10-04): the backup is restored into a separate database and checked there, the live data stays,
# and the app shows when both last succeeded.
docker compose run --rm -T backup verify > /dev/null || fail "restore test failed"
status=$(curl_ -b "$JAR" "$BASE/api/system/backups")
echo "$status" | grep -q '"backupLate":false' || fail "the app does not show a good backup ($status)"
echo "$status" | grep -q '"restoreTestLate":false' || fail "the app does not show a good restore test ($status)"
curl_ -b "$JAR" "$BASE/api/universities" | grep -q 'Smoke University' || fail "live data changed after the restore test"
left=$(docker compose exec -T db psql -U everest -Atc "SELECT count(*) FROM pg_database WHERE datname = 'everest_restore_test'")
[ "$left" = "0" ] || fail "the restore test left its database behind"
ok "restore test passed in a separate database; live data untouched"

echo "All checks passed."
