# Changelog

Meaningful changes, newest first. Each entry: date, milestone, affected areas, what and why, tests, docs, migration/config impact.

## 2026-10-20 · M1 · RG-010 Webhook Service: endpoints and subscriptions

* **Affected:** `RelayGrid.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `dotnet-tools.json` (dotnet-ef 10.0.13), `global.json` (test runner), `.editorconfig`, `src/Services/WebhookService/**`, `tests/UnitTests/**`, `tests/IntegrationTests/**`, `.github/workflows/ci.yml`, docs.
* **What:** First service. ASP.NET Core 10 minimal API with EF Core 10 + Npgsql (snake_case, schema `webhooks`, history table in-schema). Endpoint CRUD (soft delete, keyset paging with opaque cursors, PATCH semantics) and subscriptions (unique per endpoint and type, race-safe 409). Registration-time URL policy blocks non-https, userinfo, localhost and private/reserved IP literals, including obfuscated forms. Problem Details for all errors. 16 KB body limit enforced for both Content-Length and chunked bodies. `/health/live` and `/health/ready`. Migrations run via `-- migrate` as `rg_webhooks`. Dev-only tenant header, refused in Production.
* **Why:** First step of the M1 vertical slice. The endpoint is the root aggregate everything else hangs off.
* **Tests:** 96 unit + 24 integration (Testcontainers PostgreSQL 18.6 running the real `bootstrap.sql`), all pass in Debug and Release. Kestrel smoke test passes. See TEST_RESULTS.md.
* **Fixes during the work:** malformed JSON → 400 (was 500 in Development); chunked oversized body → 413 (was host-dependent); opted into Microsoft Testing Platform.
* **Config impact:** run `-- migrate` once against local Postgres. `RG_WEBHOOKS_DB_PASSWORD` must be in the environment (load `.env`).
* **Not verified:** CI on GitHub (no remote yet).

## 2026-10-19 · M0 · Design direction recorded; local infrastructure running

* **Affected:** `docs/DESIGN_SYSTEM.md` (new), `docs/assets/brand/*.svg` (new), `docs/DECISIONS.md`, `global.json`, `.env.example`, `scripts/setup/init-env.sh`, `docker-compose.yml`, `scripts/database/bootstrap.sql`, `scripts/database/verify-isolation.sh`, `infrastructure/compose/postgres/01-bootstrap.sh`, `docs/DEPLOYMENT.md`, `docs/TROUBLESHOOTING.md`, `docs/TEST_RESULTS.md` (new), tracking docs, `README.md`.
* **What:** The owner chose design direction A, Switchboard (provisional). Wrote the design system with measured contrast; seven status/neutral colours were adjusted and `--border-strong` added to pass AA. Created the Relay Path logo SVGs: icon and wordmark in dark/light variants, plus an adaptive favicon. Pinned the SDK to 10.0.402. Added Compose with PostgreSQL 18.6, RabbitMQ 4.3.6 (management) and Redis 8.2.2, all bound to localhost with health checks, and an idempotent bootstrap that creates the four schemas and roles.
* **Why:** RG-005, RG-006 and RG-008. The provisional design choice means all styling must go through tokens.
* **Tests executed:** see TEST_RESULTS.md. Isolation 28/28 pass, bootstrap idempotent, Redis and RabbitMQ auth, SDK pin.
* **Fixes during verification:** host port moved to 55432 (5432 is used by a locally installed PostgreSQL); `--auth-host=scram-sha-256` added because the image trusted loopback TCP.
* **Config impact:** a new `.env` is required (`bash scripts/setup/init-env.sh`). Existing Postgres volumes created before the SCRAM change need `docker compose down -v`.

## 2026-10-19 · M0 (planning) · Initial proposal

* **Affected:** `README.md`, `docs/**`, `docs/adr/**`, `docs/design/design-directions.html`, `.gitignore`, `.editorconfig`.
* **What:** Repository inspected (empty folder, not a git repository). Created the product specification, architecture proposal, data model, security model, service catalog, testing strategy, deployment and cost research, roadmap, ten proposed ADRs, tracking files, and an HTML preview of three visual design directions. Initialised git.
* **Why:** Stage 1–4 of the master brief: plan and get owner approval before implementation.
* **Research:** .NET lifecycle, Node.js lifecycle, package versions and free-tier limits checked against official sources on 2026-10-19 (see DEPLOYMENT_AND_COSTS.md, ADR-0001).
* **Tests executed:** none (no code exists).
* **Migration/config impact:** none.
* **Notes:** All ADRs are *Proposed*. Design direction, hosting option, sandbox-tenant model and licence await owner decisions (DECISIONS.md Q1–Q5).
