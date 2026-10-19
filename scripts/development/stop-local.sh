#!/usr/bin/env bash
# Stops services started by start-local.sh. Infrastructure keeps running (docker compose down to stop it).
set -uo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"
for pidfile in .local/pids/*; do
  [[ -f "$pidfile" ]] || continue
  name=$(basename "$pidfile")
  pid=$(cat "$pidfile")
  if kill -0 "$pid" 2>/dev/null; then kill "$pid" && echo "stopped $name"; fi
  rm -f "$pidfile"
done
# dotnet run spawns the app as a child process; make sure none are left behind (Windows and Unix).
for exe in RelayGrid.WebhookService RelayGrid.JobProcessingService RelayGrid.FailureSimulator RelayGrid.Gateway; do
  if command -v powershell >/dev/null 2>&1; then
    powershell -NoProfile -Command "Get-Process -Name '$exe' -ErrorAction SilentlyContinue | Stop-Process -Force" 2>/dev/null
  else
    pkill -f "$exe" 2>/dev/null || true
  fi
done
echo "Services stopped. Infrastructure is still up (docker compose down to stop it)."
