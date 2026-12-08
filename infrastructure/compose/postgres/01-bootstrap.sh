#!/bin/sh
# Runs once, on first initialisation of the postgres data volume (docker-entrypoint-initdb.d).
set -eu
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" \
  -v db="$POSTGRES_DB" \
  -v policy_pw="$RG_POLICY_DB_PASSWORD" \
  -v webhooks_pw="$RG_WEBHOOKS_DB_PASSWORD" \
  -v jobs_pw="$RG_JOBS_DB_PASSWORD" \
  -v simulator_pw="$RG_SIMULATOR_DB_PASSWORD" \
  -f /relaygrid/bootstrap.sql
