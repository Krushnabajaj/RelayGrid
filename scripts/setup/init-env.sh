#!/usr/bin/env bash
# Creates .env from .env.example, replacing every "change-me" with a random secret and the
# "generated-by-init-env" identity keys with a fresh ECDSA P-256 key pair (base64 PEM).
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

identity_private=""
identity_public=""
identity_keys() { # one Gateway signing pair per run: base64 of PKCS#8 / SPKI PEM, one line each
  [[ -n "$identity_private" ]] && return
  if ! command -v openssl >/dev/null 2>&1; then
    echo "openssl is needed to generate the identity key pair (Git Bash includes it)." >&2
    exit 1
  fi
  local pem
  pem="$(openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt)"
  identity_private="$(printf '%s\n' "$pem" | base64 | tr -d '\r\n')"
  identity_public="$(printf '%s\n' "$pem" | openssl pkey -pubout | base64 | tr -d '\r\n')"
}

render() { # render one .env.example line
  local line=$1
  if [[ "$line" == *"=change-me" ]]; then echo "${line%change-me}$(gen)"
  elif [[ "$line" == "RG_IDENTITY_PRIVATE_KEY=generated-by-init-env" ]]; then echo "RG_IDENTITY_PRIVATE_KEY=$identity_private"
  elif [[ "$line" == "RG_IDENTITY_PUBLIC_KEY=generated-by-init-env" ]]; then echo "RG_IDENTITY_PUBLIC_KEY=$identity_public"
  else echo "$line"; fi
}

if [[ "$mode" == "--add-missing" ]]; then
  [[ -f "$target" ]] || { echo "No .env yet; run without arguments first." >&2; exit 1; }
  if ! grep -q '^RG_IDENTITY_PRIVATE_KEY=' "$target" && ! grep -q '^RG_IDENTITY_PUBLIC_KEY=' "$target"; then
    identity_keys # the two keys must come from the same pair
  elif ! grep -q '^RG_IDENTITY_PRIVATE_KEY=' "$target" || ! grep -q '^RG_IDENTITY_PUBLIC_KEY=' "$target"; then
    echo "Only one of RG_IDENTITY_PRIVATE_KEY / RG_IDENTITY_PUBLIC_KEY is in .env; remove it and re-run to get a matching pair." >&2
    exit 1
  fi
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

identity_keys
while IFS= read -r line || [[ -n "$line" ]]; do
  render "$line"
done < "$root/.env.example" > "$target"

echo "Wrote $target with freshly generated secrets."
