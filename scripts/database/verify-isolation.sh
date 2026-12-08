#!/usr/bin/env bash
# Verifies ADR-0003 against the running compose postgres: each service role can use its own
# schema and is refused access to every other service's schema, to public, and to CREATE SCHEMA.
# Exit code 0 = all checks passed. Temporary probe tables are dropped afterwards.
set -uo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"
set -a
. ./.env
set +a

# Plain function rather than an associative array, so it also runs on macOS's bash 3.2.
pw() {
  case "$1" in
    policy) echo "$RG_POLICY_DB_PASSWORD" ;;
    webhooks) echo "$RG_WEBHOOKS_DB_PASSWORD" ;;
    jobs) echo "$RG_JOBS_DB_PASSWORD" ;;
    simulator) echo "$RG_SIMULATOR_DB_PASSWORD" ;;
  esac
}
schemas=(policy webhooks jobs simulator)
pass=0
fail=0

# run <service> <sql>: connects over TCP as rg_<service> with that role's password
run() {
  docker compose exec -T -e PGPASSWORD="$(pw "$1")" postgres \
    psql -h 127.0.0.1 -U "rg_$1" -d "${POSTGRES_DB:-relaygrid}" -v ON_ERROR_STOP=1 -qtAX -c "$2" 2>&1
}

expect_ok() {
  local out
  if out=$(run "$1" "$2"); then echo "PASS  rg_$1: $3"; pass=$((pass + 1))
  else echo "FAIL  rg_$1: $3 -> $out"; fail=$((fail + 1)); fi
}

expect_denied() {
  local out
  if out=$(run "$1" "$2"); then echo "FAIL  rg_$1: $3 (was allowed)"; fail=$((fail + 1))
  elif grep -q "permission denied" <<<"$out"; then echo "PASS  rg_$1: $3 (denied)"; pass=$((pass + 1))
  else echo "FAIL  rg_$1: $3 -> unexpected error: $out"; fail=$((fail + 1)); fi
}

for s in "${schemas[@]}"; do
  expect_ok "$s" "CREATE TABLE IF NOT EXISTS _isolation_probe(id int); INSERT INTO _isolation_probe VALUES (1);" \
    "create and write in own schema '$s'"
done

for s in "${schemas[@]}"; do
  for o in "${schemas[@]}"; do
    [[ "$s" == "$o" ]] && continue
    expect_denied "$s" "SELECT count(*) FROM $o._isolation_probe" "read $o._isolation_probe"
  done
done

for s in "${schemas[@]}"; do
  expect_denied "$s" "CREATE TABLE public._probe(id int)" "create table in public"
  expect_denied "$s" "CREATE SCHEMA rogue_$s" "create a new schema"
done

for s in "${schemas[@]}"; do
  if out=$(docker compose exec -T -e PGPASSWORD="wrong-$RANDOM" postgres \
      psql -h 127.0.0.1 -U "rg_$s" -d "${POSTGRES_DB:-relaygrid}" -qtAX -c "SELECT 1" 2>&1); then
    echo "FAIL  rg_$s: login with a wrong password was accepted"; fail=$((fail + 1))
  elif grep -q "password authentication failed" <<<"$out"; then
    echo "PASS  rg_$s: wrong password rejected"; pass=$((pass + 1))
  else echo "FAIL  rg_$s: wrong password -> unexpected error: $out"; fail=$((fail + 1)); fi
done

for s in "${schemas[@]}"; do run "$s" "DROP TABLE IF EXISTS _isolation_probe" >/dev/null; done

echo "----"
echo "passed: $pass  failed: $fail"
[[ $fail -eq 0 ]]
