-- RelayGrid database bootstrap (ADR-0003: one schema and one login role per service).
-- Idempotent: safe to run repeatedly. Run as the database owner / superuser:
--   psql -v ON_ERROR_STOP=1 -v db=relaygrid \
--        -v policy_pw=... -v webhooks_pw=... -v jobs_pw=... -v simulator_pw=... \
--        -f scripts/database/bootstrap.sql
-- Locally this runs automatically on the first start of the postgres container.

\set ON_ERROR_STOP on

-- 1. Login roles: created if missing; passwords always re-synced with the supplied values.
SELECT format('CREATE ROLE %I LOGIN', r.name)
FROM (VALUES ('rg_policy'), ('rg_webhooks'), ('rg_jobs'), ('rg_simulator')) AS r(name)
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r.name)
\gexec

SELECT format('ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD %L', r.name, r.pw)
FROM (VALUES ('rg_policy', :'policy_pw'), ('rg_webhooks', :'webhooks_pw'),
             ('rg_jobs', :'jobs_pw'), ('rg_simulator', :'simulator_pw')) AS r(name, pw)
\gexec

-- 2. Nobody gets implicit rights on the database or the public schema.
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"db" TO rg_policy, rg_webhooks, rg_jobs, rg_simulator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;

-- 3. One schema per service, owned by that service's role. Owners can create tables
--    (EF Core migrations); other roles have no USAGE, so they cannot reach the tables at all.
CREATE SCHEMA IF NOT EXISTS policy    AUTHORIZATION rg_policy;
CREATE SCHEMA IF NOT EXISTS webhooks  AUTHORIZATION rg_webhooks;
CREATE SCHEMA IF NOT EXISTS jobs      AUTHORIZATION rg_jobs;
CREATE SCHEMA IF NOT EXISTS simulator AUTHORIZATION rg_simulator;
ALTER SCHEMA policy    OWNER TO rg_policy;
ALTER SCHEMA webhooks  OWNER TO rg_webhooks;
ALTER SCHEMA jobs      OWNER TO rg_jobs;
ALTER SCHEMA simulator OWNER TO rg_simulator;

-- 4. Each role resolves unqualified names in its own schema only.
ALTER ROLE rg_policy    IN DATABASE :"db" SET search_path = policy;
ALTER ROLE rg_webhooks  IN DATABASE :"db" SET search_path = webhooks;
ALTER ROLE rg_jobs      IN DATABASE :"db" SET search_path = jobs;
ALTER ROLE rg_simulator IN DATABASE :"db" SET search_path = simulator;
