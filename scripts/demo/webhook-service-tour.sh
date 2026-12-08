#!/usr/bin/env bash
# A narrated tour of what the Webhook Service does today, using curl against the locally running service.
# Prerequisites: docker compose up -d, and the service running on http://localhost:5101 (docs/DEPLOYMENT.md).
# Uses a fresh random tenant each run, so it never collides with earlier data. Talks to localhost only.
set -euo pipefail

BASE="${RELAYGRID_WEBHOOKS_URL:-http://localhost:5101}"
# Where the Job Service delivers the tour's webhooks. The default is the Job Service's own health endpoint, which
# answers POSTs with 200, so deliveries never leave this machine. (Inside the `app` containers use http://localhost:8080/health/live.)
RECEIVER="${RECEIVER:-http://localhost:5102/health/live}"
for url in "$BASE" "$RECEIVER"; do
  case "$url" in
    http://localhost:*|http://127.0.0.1:*) ;;
    *) echo "Refusing to use $url: this tour only talks to localhost." >&2; exit 1 ;;
  esac
done

new_uuid() { # Linux, macOS, then Windows (Git Bash)
  cat /proc/sys/kernel/random/uuid 2>/dev/null ||
    { command -v uuidgen >/dev/null && uuidgen | tr 'A-Z' 'a-z'; } ||
    powershell -NoProfile -Command "[guid]::NewGuid().ToString()" | tr -d '\r'
}
TENANT="$(new_uuid)"
OTHER_TENANT="$(new_uuid)"
KEY="tour-$(date +%s)"

step() { printf '\n\033[1;33m▶ %s\033[0m\n' "$1"; }
call() { # call <method> <path> [body] [extra curl args...] -> prints status line and body
  local method=$1 path=$2 body=${3:-}; shift 3 || shift $#
  local args=(-s -i -X "$method" "$BASE$path" -H "X-RelayGrid-Dev-Tenant: $TENANT" "$@")
  [[ -n "$body" ]] && args+=(-H "Content-Type: application/json" --data "$body")
  # Show the status line, the few headers that matter here, and the body.
  curl "${args[@]}" | tr -d '\r' | awk '
    NR == 1 { print "  " $0; next }
    !body && tolower($0) ~ /^(location|idempotent-replayed|retry-after):/ { print "  " $0; next }
    !body && /^$/ { body = 1; next }
    body { print "  " $0 }'
}
field() { sed -n "s/.*\"$1\":\"\\([^\"]*\\)\".*/\\1/p" | head -1; }

curl -sf "$BASE/health/ready" >/dev/null || { echo "The Webhook Service is not reachable at $BASE. Start it first (docs/DEPLOYMENT.md)." >&2; exit 1; }
echo "Tenant for this tour: $TENANT"

step "1. Register two endpoints. One will get invoice.paid, the other gets every event type (*)."
EP1=$(curl -s -X POST "$BASE/v1/endpoints" -H "X-RelayGrid-Dev-Tenant: $TENANT" -H "Content-Type: application/json" \
  --data "{\"url\":\"$RECEIVER?team=billing\",\"description\":\"Billing\",\"retryPolicy\":\"demo-fast\"}" | field id)
EP2=$(curl -s -X POST "$BASE/v1/endpoints" -H "X-RelayGrid-Dev-Tenant: $TENANT" -H "Content-Type: application/json" \
  --data "{\"url\":\"$RECEIVER?team=audit\",\"description\":\"Audit log\",\"retryPolicy\":\"demo-fast\"}" | field id)
echo "  billing endpoint: $EP1"
echo "  audit endpoint:   $EP2"
call POST "/v1/endpoints/$EP1/subscriptions" '{"eventType":"invoice.paid"}'
call POST "/v1/endpoints/$EP2/subscriptions" '{"eventType":"*"}'

step "2. Send an invoice.paid event with an Idempotency-Key. 202 means it is stored, not yet delivered."
call POST /v1/events '{"eventType":"invoice.paid","payload":{"invoiceId":"inv_1001","amount":4200}}' -H "Idempotency-Key: $KEY"

step "3. The client times out and retries with the same key: the original answer is replayed, nothing is duplicated."
call POST /v1/events '{"eventType":"invoice.paid","payload":{"invoiceId":"inv_1001","amount":4200}}' -H "Idempotency-Key: $KEY"

step "4. A buggy client reuses the key for a different event: 409 Conflict."
call POST /v1/events '{"eventType":"invoice.paid","payload":{"invoiceId":"inv_1001","amount":9999}}' -H "Idempotency-Key: $KEY"

step "5. Read the event back: payload exactly as sent, one delivery per subscribed endpoint."
EVT=$(curl -s "$BASE/v1/events?limit=1" -H "X-RelayGrid-Dev-Tenant: $TENANT" | field id)
sleep 1 # with the Job Service running, both deliveries are usually done by now
call GET "/v1/events/$EVT"

step "6. Security: a cloud-metadata URL is refused at registration (SSRF protection)."
call POST /v1/endpoints '{"url":"https://169.254.169.254/latest/meta-data"}'

step "7. Tenant isolation: a different tenant gets 404 for the same event id."
TENANT="$OTHER_TENANT" call GET "/v1/events/$EVT"

printf '\n\033[1;32mDone.\033[0m With the Job Service running the deliveries show "succeeded"; without it they wait as "pending".\n'
