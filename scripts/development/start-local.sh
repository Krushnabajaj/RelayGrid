#!/usr/bin/env bash
# Starts the local RelayGrid stack: Compose infrastructure, migrations, then each service in the background.
# Logs: .local/logs/<service>.log   Stop with: bash scripts/development/stop-local.sh
# --observability also starts Grafana/Tempo/Loki/Prometheus on http://127.0.0.1:3000 and sends the services' telemetry there.
# Everything binds to localhost; nothing is exposed beyond this machine.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 ASPNETCORE_ENVIRONMENT=Development
[[ -f .env ]] || { echo "No .env: run bash scripts/setup/init-env.sh first." >&2; exit 1; }
bash scripts/setup/init-env.sh --add-missing >/dev/null
set -a; . ./.env; set +a

profiles=()
if [[ "${1:-}" == "--observability" ]]; then
  profiles=(--profile observability)
  export OTEL_EXPORTER_OTLP_ENDPOINT="${OTEL_EXPORTER_OTLP_ENDPOINT:-http://localhost:4317}"
  export OTEL_METRIC_EXPORT_INTERVAL="${OTEL_METRIC_EXPORT_INTERVAL:-10000}" # ms; the SDK default (60 s) is too coarse for per-minute rates
fi

echo "Starting infrastructure (PostgreSQL, RabbitMQ, Redis${profiles:+, observability})..."
docker compose "${profiles[@]}" up -d --wait >/dev/null

# name|project|url — only services that exist in this checkout are started.
services=(
  "webhook-service|src/Services/WebhookService/RelayGrid.WebhookService|http://localhost:5101"
  "job-service|src/Services/JobProcessingService/RelayGrid.JobProcessingService|http://localhost:5102"
  "simulator|src/Services/FailureSimulator/RelayGrid.FailureSimulator|http://localhost:5103"
  "gateway|src/Gateway/RelayGrid.Gateway|http://localhost:5100"
)

mkdir -p .local/logs .local/pids
dotnet build RelayGrid.slnx -clp:ErrorsOnly -v quiet >/dev/null

for entry in "${services[@]}"; do
  IFS='|' read -r name project url <<<"$entry"
  [[ -d "$project" ]] || continue
  if [[ -f ".local/pids/$name" ]] && kill -0 "$(cat ".local/pids/$name")" 2>/dev/null; then
    echo "  $name already running ($url)"; continue
  fi
  echo "  migrating $name"
  dotnet run --project "$project" --no-build --no-launch-profile -- migrate >".local/logs/$name.migrate.log" 2>&1 || {
    if grep -q "does not support\|No migrations\|Unhandled" ".local/logs/$name.migrate.log"; then :; fi
  }
  ASPNETCORE_URLS="$url" nohup dotnet run --project "$project" --no-build --no-launch-profile >".local/logs/$name.log" 2>&1 &
  echo $! > ".local/pids/$name"
  echo "  started $name on $url"
done

echo "Waiting for health checks..."
for entry in "${services[@]}"; do
  IFS='|' read -r name project url <<<"$entry"
  [[ -d "$project" ]] || continue
  for _ in $(seq 1 60); do curl -sf "$url/health/live" >/dev/null && break; sleep 1; done
  printf '  %-16s %s  ready=%s\n' "$name" "$url" "$(curl -s "$url/health/ready" || echo unreachable)"
done
echo "Explorers: http://localhost:5101/scalar (webhooks), http://localhost:5102/scalar (jobs)"
if [[ -n "${OTEL_EXPORTER_OTLP_ENDPOINT:-}" ]]; then echo "Telemetry: $OTEL_EXPORTER_OTLP_ENDPOINT  →  Grafana http://127.0.0.1:3000 (dashboard: RelayGrid — Delivery overview)"; fi
