#!/usr/bin/env bash
# Creates .env from .env.example, replacing every "change-me" with a random secret.
# Refuses to overwrite an existing .env unless --force is given.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
target="$root/.env"

if [[ -f "$target" && "${1:-}" != "--force" ]]; then
  echo ".env already exists. Re-run with --force to regenerate (this changes all local passwords; recreate volumes afterwards)." >&2
  exit 1
fi

gen() { # 32 url-safe characters
  if command -v openssl >/dev/null 2>&1; then openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c 32
  else tr -dc 'A-Za-z0-9' </dev/urandom | head -c 32; fi
}

while IFS= read -r line || [[ -n "$line" ]]; do
  if [[ "$line" == *"=change-me" ]]; then echo "${line%change-me}$(gen)"; else echo "$line"; fi
done < "$root/.env.example" > "$target"

echo "Wrote $target with freshly generated secrets."
