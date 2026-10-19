#!/usr/bin/env bash
# Creates .env from .env.example, replacing every "change-me" with a random secret.
#   bash scripts/setup/init-env.sh                 create .env (refuses to overwrite)
#   bash scripts/setup/init-env.sh --add-missing   append keys added to .env.example since .env was created
#   bash scripts/setup/init-env.sh --force         regenerate everything (changes all local passwords;
#                                                  recreate the database volume afterwards)
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
target="$root/.env"
mode="${1:-}"

gen() { # 32 url-safe characters
  if command -v openssl >/dev/null 2>&1; then openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c 32
  else tr -dc 'A-Za-z0-9' </dev/urandom | head -c 32; fi
}

render() { # render one .env.example line
  local line=$1
  if [[ "$line" == *"=change-me" ]]; then echo "${line%change-me}$(gen)"; else echo "$line"; fi
}

if [[ "$mode" == "--add-missing" ]]; then
  [[ -f "$target" ]] || { echo "No .env yet; run without arguments first." >&2; exit 1; }
  added=0
  while IFS= read -r line || [[ -n "$line" ]]; do
    [[ "$line" =~ ^([A-Za-z_][A-Za-z0-9_]*)= ]] || continue
    key="${BASH_REMATCH[1]}"
    if ! grep -q "^${key}=" "$target"; then
      render "$line" >> "$target"
      echo "Added $key"
      added=$((added + 1))
    fi
  done < "$root/.env.example"
  echo "$added key(s) added to $target."
  exit 0
fi

if [[ -f "$target" && "$mode" != "--force" ]]; then
  echo ".env already exists. Use --add-missing for new keys, or --force to regenerate everything." >&2
  exit 1
fi

while IFS= read -r line || [[ -n "$line" ]]; do
  render "$line"
done < "$root/.env.example" > "$target"

echo "Wrote $target with freshly generated secrets."
