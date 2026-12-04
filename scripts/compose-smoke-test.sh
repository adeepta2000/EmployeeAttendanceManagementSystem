#!/usr/bin/env bash
# Brings the docker-compose stack up from nothing and checks that it is a working, seeded application:
#   1. the migrate step exits 0, the API is ready and the client serves the sign-in page;
#   2. a demo HR manager signs in through the client (the BFF) and sees the seeded company;
#   3. running the migrate step again changes nothing (idempotent seed).
# Needs .env (see .env.example) or the same variables exported. Leaves the stack running;
# `docker compose down -v` removes it. CI runs it on a fresh runner (.github/workflows/ci.yml).
#
#   bash scripts/compose-smoke-test.sh
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ -f .env ]]; then
  set -a
  # shellcheck disable=SC1091
  . ./.env
  set +a
fi
: "${DEMO_PASSWORD:?Set DEMO_PASSWORD (in .env or the environment)}"

client="http://localhost:${CLIENT_PORT:-3000}"
api="http://localhost:${API_PORT:-5216}"
hr_email="farhana.rahman@nordwin.example"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

fail() {
  echo "FAIL: $*" >&2
  docker compose ps -a >&2 || true
  docker compose logs --no-color --tail 80 >&2 || true
  exit 1
}

health() { docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}{{.State.Status}}{{end}}' "$1" 2>/dev/null; }

echo "==> docker compose up"
docker compose up --detach ${SMOKE_BUILD:+--build}

echo "==> waiting for the client to be healthy (SQL Server, migrate and api start first)"
deadline=$((SECONDS + ${SMOKE_TIMEOUT_SECONDS:-600}))
while :; do
  migrate_id="$(docker compose ps --all --quiet migrate)"
  if [[ -n "$migrate_id" ]]; then
    state="$(docker inspect --format '{{.State.Status}} {{.State.ExitCode}}' "$migrate_id")"
    [[ "$state" == exited\ [1-9]* ]] && fail "the migrate step failed ($state)"
  fi
  client_id="$(docker compose ps --quiet client)"
  [[ -n "$client_id" && "$(health "$client_id")" == healthy ]] && break
  (( SECONDS > deadline )) && fail "the stack wasn't healthy after ${SMOKE_TIMEOUT_SECONDS:-600}s"
  sleep 5
done
echo "    migrate exited 0; sqlserver, api and client are healthy"

echo "==> API readiness, security headers and host filtering"
curl --fail --silent --show-error --dump-header "$work/api.headers" --output /dev/null "$api/health/ready"   || fail "GET $api/health/ready"
grep -qi '^x-content-type-options: nosniff' "$work/api.headers" || fail "no X-Content-Type-Options from the API"
grep -qi "^content-security-policy: default-src 'none'" "$work/api.headers" || fail "no Content-Security-Policy from the API"
[[ "$(curl --silent --output /dev/null --write-out '%{http_code}' --header 'Host: attacker.example' "$api/health/ready")" == 400 ]]   || fail "the API answered a Host it doesn't list in AllowedHosts"

echo "==> client sign-in page and security headers"
curl --fail --silent --show-error --dump-header "$work/login.headers" --output /dev/null "$client/login" \
  || fail "GET $client/login"
grep -qi '^content-security-policy:' "$work/login.headers" || fail "no Content-Security-Policy on /login"
grep -qi '^x-frame-options: DENY' "$work/login.headers" || fail "no X-Frame-Options on /login"

# The page sets the anti-forgery cookie (__Host-nw_csrf in production); the sign-in POST echoes it in
# X-CSRF-Token, as the app's own fetch does. Cookies are handed back by hand: curl keeps Secure cookies
# off plain http.
csrf_cookie="$(tr -d '\r' <"$work/login.headers" | sed -n 's/^[Ss]et-[Cc]ookie: \(\(__Host-\)\{0,1\}nw_csrf=[^;]*\).*/\1/p' | head -n 1)"
[[ -n "$csrf_cookie" ]] || fail "/login set no anti-forgery cookie"

echo "==> sign in through the BFF as $hr_email"
status="$(curl --silent --show-error --output "$work/login.json" --dump-header "$work/session.headers" \
  --write-out '%{http_code}' --request POST "$client/api/auth/login" \
  --header "Origin: $client" --header 'Content-Type: application/json' \
  --header "Cookie: $csrf_cookie" --header "X-CSRF-Token: ${csrf_cookie#*=}" \
  --data "{\"email\":\"$hr_email\",\"password\":\"$DEMO_PASSWORD\"}")"
[[ "$status" == 200 ]] || fail "sign-in returned $status: $(cat "$work/login.json")"

# Keep the cookies that were set; skip the ones cleared (empty value), as a browser would.
cookies="$(tr -d '\r' <"$work/session.headers" | sed -n 's/^[Ss]et-[Cc]ookie: \([^=;]*=[^;][^;]*\).*/\1/p' | paste -sd ';' -)"
[[ "$cookies" == *nw_at=* ]] || fail "sign-in set no session cookie"

employee_count() {
  curl --fail --silent --show-error --header "Cookie: $cookies" "$client/api/backend/employees?page=1&pageSize=1" \
    | sed -n 's/.*"totalCount":\([0-9]*\).*/\1/p'
}

before="$(employee_count)" || fail "GET /api/backend/employees through the BFF"
[[ "$before" =~ ^[0-9]+$ && "$before" -ge 100 ]] || fail "expected the seeded company (~120 employees), got '$before'"
echo "    $before employees seeded"

echo "==> run the migrate step again: it must change nothing"
docker compose run --rm --no-deps -T migrate >"$work/migrate-again.log" 2>&1 || { cat "$work/migrate-again.log" >&2; fail "second migrate run"; }
grep -q 'Demo data not seeded' "$work/migrate-again.log" || { cat "$work/migrate-again.log" >&2; fail "second migrate run didn't skip the demo seed"; }
after="$(employee_count)"
[[ "$after" == "$before" ]] || fail "employee count changed from $before to $after"
echo "    still $after employees"

echo "PASS: $client is up and seeded. Sign in as $hr_email (or admin@nordwin.example) with DEMO_PASSWORD."
