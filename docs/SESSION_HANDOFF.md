# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-19 (end of session 1, second milestone step)

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**M0 Foundations, almost done.** Infrastructure runs locally and is verified. The design direction is chosen.

## 3. Current milestone
M0 → M1. Remaining M0 item: RG-007 (CI), which needs the first .NET project and is therefore folded into RG-010.

## 4. Completed (verified)
* Planning docs and ten *Proposed* ADRs (commit `66f2a86`).
* **Design:** the owner chose **A "Switchboard"**, provisionally ("for now, will change later"). It is recorded in [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) with contrast-checked tokens. The logo SVGs are in `docs/assets/brand/`.
* `global.json` pins SDK 10.0.402 (`latestPatch`).
* `.env.example` and `scripts/setup/init-env.sh` generate random local secrets into a git-ignored `.env`.
* `docker-compose.yml` runs PostgreSQL 18.6, RabbitMQ 4.3.6 (management) and Redis 8.2.2, all healthy and localhost-only.
* `scripts/database/bootstrap.sql` (idempotent) creates schemas `policy`, `webhooks`, `jobs` and `simulator`, each with its own role. `scripts/database/verify-isolation.sh` passes **28/28** (see [TEST_RESULTS.md](TEST_RESULTS.md)).

## 5. Partially implemented
Nothing.

## 6. Remaining
[TASK_BOARD.md](TASK_BOARD.md), from RG-010 onward (M1 vertical slice).

## 7. Repository structure (actual)
```
README.md  .gitignore  .editorconfig  .env.example  global.json  docker-compose.yml
docs/                       planning + tracking docs, adr/, design/, assets/brand/
scripts/setup/              init-env.sh
scripts/database/           bootstrap.sql, verify-isolation.sh
infrastructure/compose/postgres/01-bootstrap.sh
```

## 8. Decisions made
* **Accepted (provisional):** visual direction Switchboard and the Relay Path logo. **All UI styling must go through `tokens.css`**, so the direction can be swapped later.
* **Proposed** (still awaiting owner review): ADR-0001 to ADR-0010. The work so far is consistent with them (ADR-0001 SDK pin, ADR-0003 schemas and roles).

## 9. Technologies and versions in use
SDK 10.0.402 · postgres:18.6-alpine · rabbitmq:4.3.6-management-alpine · redis:8.2.2-alpine (Redis 8.x licence: RSALv2 / SSPLv1 / AGPLv3, our choice; fine for local development. Valkey is the BSD drop-in alternative if that matters later). Planned packages, to re-check before pinning: Npgsql EF Core 10.0.3, OpenTelemetry 1.20.0, RabbitMQ.Client 7.2.2, Testcontainers 4.16.0.

## 10. Run commands
```bash
bash scripts/setup/init-env.sh
```
```bash
docker compose up -d
```
Postgres is on **127.0.0.1:55432** (not 5432: the owner has a local PostgreSQL there). RabbitMQ UI: http://127.0.0.1:15672.

## 11. Test commands
```bash
bash scripts/database/verify-isolation.sh
```

## 12. Test results / known failures
28/28 pass, 2026-10-19. There are no unit or integration tests yet.

## 13. Database migrations
None. Schemas exist but are empty.

## 14. Environment (owner's machine, observed 2026-10-19)
* Windows 11, Git Bash and PowerShell 5.1. In Git Bash, use `MSYS_NO_PATHCONV=1` for `docker exec` commands that pass container paths.
* Docker Desktop is a per-user install at `%LOCALAPPDATA%\Programs\DockerDesktop`; the agent started it this session.
* **Node.js 20.16 is end-of-life. Upgrade to Node 24 LTS before M5.**
* k6 and `gh` are not installed.
* The project lives under OneDrive (Q5 open). Watch for sync conflicts once `bin/obj` and `node_modules` appear.

## 15. Deployment status
Not deployed; no cloud accounts. Hosting option Q2 is open.

## 16. Blockers / open owner decisions
Q2 (hosting), Q3 (sandbox tenants, ADR-0009; needed by M2), Q4 (licence; needed before a public GitHub push), Q5 (OneDrive).

## 17. Relevant files
| File | Responsibility |
|---|---|
| docker-compose.yml | Local infrastructure |
| scripts/database/bootstrap.sql | Schemas, roles and grants (runs on first Postgres start; idempotent) |
| scripts/database/verify-isolation.sh | Smoke check for ADR-0003 |
| docs/DESIGN_SYSTEM.md | Tokens and component rules for the frontend |
| docs/ARCHITECTURE.md | Source of truth for the design |
| docs/TASK_BOARD.md | Next tasks |

## 18. Next recommended task
**RG-010 → RG-011:** create `RelayGrid.slnx`, `Directory.Build.props` (`net10.0`, nullable, implicit usings, `TreatWarningsAsErrors`), `Directory.Packages.props` (central package management) and the first project, `src/Services/WebhookService/RelayGrid.WebhookService` (ASP.NET Core minimal API). It connects as `rg_webhooks`, has its first EF Core migration (endpoints, subscriptions) and a health endpoint. Add `tests/IntegrationTests` with a Testcontainers PostgreSQL fixture that runs `bootstrap.sql`, and the CI workflow (RG-007).

## 19. Acceptance criteria
* `dotnet build` on a clean checkout: 0 warnings, 0 errors.
* The migration applies as `rg_webhooks` and creates tables only in `webhooks`.
* `POST/GET /v1/endpoints` work. Invalid input returns RFC 9457 Problem Details.
* An integration test (Testcontainers) covers endpoint CRUD, plus the ADR-0003 isolation rule in C#.
* CI runs build and tests on push. Docs are updated with real output.

## 20. Warnings for the next agent
* *Proposed* ADRs are not approvals. Switchboard is approved, but provisional.
* No cloud accounts, paid resources or domains without asking.
* No empty projects or placeholder directories.
* The worker must not poll the database constantly (ARCHITECTURE §9.3a).
* Never use literal colours or fonts in frontend components; use tokens only.
* `docker compose down -v` deletes all local data. Use it only deliberately.

## 21. Links
[ARCHITECTURE](ARCHITECTURE.md) · [DECISIONS](DECISIONS.md) · [ADRs](adr/) · [DESIGN_SYSTEM](DESIGN_SYSTEM.md) · [DEPLOYMENT](DEPLOYMENT.md) · [TEST_RESULTS](TEST_RESULTS.md) · [TROUBLESHOOTING](TROUBLESHOOTING.md)
