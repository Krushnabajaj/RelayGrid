#!/usr/bin/env bash
# Starts the local RelayGrid stack: Compose infrastructure, migrations, then each service in the background.
# Logs: .local/logs/<service>.log   Stop with: bash scripts/development/stop-local.sh
# --observability also starts Grafana/Tempo/Loki/Prometheus on http://127.0.0.1:3000 and sends the services' telemetry there.
# --no-web skips building the dashboard (src/Web); the Gateway then serves only the API.
# Everything binds to localhost; nothing is exposed beyond this machine.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 ASPNETCORE_ENVIRONMENT=Development
[[ -f .env ]] || { echo "No .env: run bash scripts/setup/init-env.sh first." >&2; exit 1; }
bash scripts/setup/init-env.sh --add-missing >/dev/null
set -a; . ./.env; set +a

profiles=()
build_web=1
for arg in "$@"; do
  case "$arg" in
    --observability)
      profiles=(--profile observability)
      export OTEL_EXPORTER_OTLP_ENDPOINT="${OTEL_EXPORTER_OTLP_ENDPOINT:-http://localhost:4317}"
      export OTEL_METRIC_EXPORT_INTERVAL="${OTEL_METRIC_EXPORT_INTERVAL:-10000}" # ms; the SDK default (60 s) is too coarse for per-minute rates
      ;;
    --no-web) build_web=0 ;;
    *) echo "Unknown option $arg (use --observability and/or --no-web)." >&2; exit 2 ;;
  esac
done

echo "Starting infrastructure (PostgreSQL, RabbitMQ, Redis${profiles:+, observability})..."
docker compose ${profiles[@]+"${profiles[@]}"} up -d --wait >/dev/null

# name|project|url: only services that exist in this checkout are started.
services=(
  "webhook-service|src/Services/WebhookService/RelayGrid.WebhookService|http://localhost:5101"
  "job-service|src/Services/JobProcessingService/RelayGrid.JobProcessingService|http://localhost:5102"
  "simulator|src/Services/FailureSimulator/RelayGrid.FailureSimulator|http://localhost:5103"
  "gateway|src/Gateway/RelayGrid.Gateway|http://localhost:5100"
)

mkdir -p .local/logs .local/pids
dotnet build RelayGrid.slnx -clp:ErrorsOnly -v quiet >/dev/null

# The Gateway serves the built dashboard from src/Web/dist (Gateway:WebRoot in its Development settings).
if [[ $build_web == 1 && -f src/Web/package.json ]]; then
  if command -v npm >/dev/null 2>&1; then
    echo "Building the dashboard (src/Web)..."
    if ! ( cd src/Web && { [[ -d node_modules ]] || npm ci --no-audit --no-fund >/dev/null; } && npm run build >/dev/null 2>&1 ); then
      echo "  dashboard build failed: run 'npm run build' in src/Web to see why. Continuing with the API only." >&2
    fi
  else
    echo "  npm not found: the dashboard isn't built (the API still works)." >&2
  fi
fi

for entry in "${services[@]}"; do
  IFS='|' read -r name project url <<<"$entry"
  [[ -d "$project" ]] || continue
  if [[ -f ".local/pids/$name" ]] && kill -0 "$(cat ".local/pids/$name")" 2>/dev/null; then
    echo "  $name already running ($url)"; continue
  fi
  echo "  migrating $name"
  dotnet run --project "$project" --no-build --no-launch-profile -- migrate >".local/logs/$name.migrate.log" 2>&1 ||
    echo "  migrating $name failed; see .local/logs/$name.migrate.log" >&2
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
echo
echo "Open http://localhost:5100 : dashboard and API, through the Gateway (start with the guided demo)."
echo "API explorers (Development): http://localhost:5100/scalar (Gateway), :5101/scalar, :5102/scalar, :5103/scalar"
if [[ -n "${OTEL_EXPORTER_OTLP_ENDPOINT:-}" ]]; then echo "Telemetry: $OTEL_EXPORTER_OTLP_ENDPOINT  →  Grafana http://127.0.0.1:3000 (dashboard: RelayGrid delivery overview)"; fi
