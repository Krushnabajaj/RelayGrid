# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-20 (end of session 1, after RG-010)

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**M1 vertical slice, started.** The first service exists and is tested.

## 3. Current milestone
M1 (RG-010 to RG-020). RG-010 is done. Next is RG-011.

## 4. Completed (verified)
* Planning docs and ten *Proposed* ADRs.
* Design: **A "Switchboard"**, accepted provisionally ([DESIGN_SYSTEM.md](DESIGN_SYSTEM.md)). The logo will be confirmed later; the owner has PNG ideas in `logo-ideas/`, which is untracked on purpose.
* Local infrastructure via Compose (PostgreSQL 18.6 on **55432**, RabbitMQ 4.3.6, Redis 8.2.2). Schema and role isolation passes 28/28.
* **Webhook Service (RG-010):** endpoint CRUD and subscriptions, URL policy, Problem Details, 16 KB body limit, health checks, first migration. **120 tests pass** (96 unit, 24 integration). See [TEST_RESULTS.md](TEST_RESULTS.md).

## 5. Partially implemented
* CI workflow `.github/workflows/ci.yml`: written and its steps pass locally, but **it has never run on GitHub** (no remote yet).
* Tenant isolation: the data layer is done, but the tenant comes from the dev-only header `X-RelayGrid-Dev-Tenant` until M2.

## 6. Remaining
[TASK_BOARD.md](TASK_BOARD.md): RG-011 → RG-020, then M2+.

## 7. Repository structure (actual)
```
RelayGrid.slnx  Directory.Build.props  Directory.Packages.props  global.json  dotnet-tools.json
docker-compose.yml  .env.example  .github/workflows/ci.yml
src/Services/WebhookService/RelayGrid.WebhookService/
    Domain/          WebhookEndpoint, Subscription, EndpointUrlPolicy, BlockedAddressRanges, PrefixedId, EventTypeName, RetryPolicyName, DbTime
    Infrastructure/  WebhooksDbContext (tenant query filters), TenantContext, DatabaseConnection, Migrations/
    Api/             EndpointsApi, Contracts, Cursor, DevTenantFilter, RequestBodyLimit, BadRequestExceptionHandler
    Program.cs       (supports `-- migrate`)
tests/UnitTests/            (no Docker needed)
tests/IntegrationTests/     Infrastructure/DatabaseFixture + WebhookServiceFactory (Testcontainers)
scripts/  infrastructure/  docs/
logo-ideas/   untracked, owner's files: do not commit or delete
```

## 8. Decisions made
* Accepted: Switchboard (provisional). UI styling must go through tokens.
* Proposed (consistent with the code so far): ADR-0001 to ADR-0010.
* Implementation choices made this session, all recorded in code comments and docs:
  * prefixed ids (`ep_` / `sub_` + 32 hex) over UUIDv7;
  * keyset cursors on (created_at, id);
  * soft delete for endpoints;
  * timestamps truncated to microseconds;
  * migrations as an explicit step;
  * manual validation rather than the .NET 10 validation generator, for clearer domain error messages;
  * Microsoft Testing Platform.

## 9. Technologies and versions in use
SDK 10.0.402 · EF Core 10.0.13 · Npgsql EF 10.0.3 · EFCore.NamingConventions 10.0.1 · Microsoft.AspNetCore.OpenApi 10.0.13 · xunit.v3 4.0.2 · Testcontainers.PostgreSql 4.16.0 · Mvc.Testing 10.0.13 · dotnet-ef 10.0.13 (local tool). Images: postgres:18.6-alpine, rabbitmq:4.3.6-management-alpine, redis:8.2.2-alpine.

## 10. Run commands
Load the environment, start the infrastructure, apply migrations, run the service:
```bash
set -a; . ./.env; set +a
```
```bash
docker compose up -d
```
```bash
dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService -- migrate
```
```bash
dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService
```
The service listens on http://localhost:5101. Send the `X-RelayGrid-Dev-Tenant: <uuid>` header on `/v1` calls.

## 11. Test commands
```bash
dotnet test
```
Docker must be running. `bash scripts/database/verify-isolation.sh` checks the Compose database.

## 12. Test results / known failures
120/120 pass (2026-10-20, Debug and Release). No known failures.

## 13. Database migrations
`webhooks`: `20261019182748_InitialEndpointsAndSubscriptions`, applied to local Compose. Other schemas are empty.

## 14. Environment (owner's machine)
* Windows 11 with Git Bash. Use `MSYS_NO_PATHCONV=1` when passing container paths to `docker exec`.
* Docker Desktop is a per-user install at `%LOCALAPPDATA%\Programs\DockerDesktop`. It must be running for the integration tests.
* The owner's own PostgreSQL occupies port 5432. Don't touch it.
* Node.js 20.16 is end-of-life. Upgrade to Node 24 before frontend work (M5).
* k6 and `gh` are not installed. The project is under OneDrive (Q5).

## 15. Deployment status
Not deployed. There is no git remote.

## 16. Blockers / open owner decisions
Q2 (hosting), Q3 (sandbox tenants; needed by M2), Q4 (licence; needed before a public push and the first CI run), Q5 (OneDrive). The logo is deferred by the owner.

## 17. Relevant files
| File | Responsibility |
|---|---|
| src/.../Api/EndpointsApi.cs | All v1 endpoint and subscription routes |
| src/.../Infrastructure/WebhooksDbContext.cs | Schema, mappings, tenant query filters |
| src/.../Domain/EndpointUrlPolicy.cs | Registration-time destination rules |
| tests/IntegrationTests/Infrastructure/* | Container plus in-memory host used by every integration test |
| docs/KNOWN_LIMITATIONS.md | What is incomplete or simplified |

## 18. Next recommended task
**RG-011: durable event acceptance.**
* Build `POST /v1/events` (`eventType`, `payload` as a JSON object, ≤ 256 KB) with an `Idempotency-Key` header.
* In one transaction, insert the event, one `deliveries` row per matching subscription (exact type or `*`, enabled endpoints only), and one `outbox` row per delivery.
* Return 202 `{ id: "evt_…", deliveries: [...] }`.
* Add `GET /v1/events/{id}`.
* Adjust the body limit per route: 256 KB for events, 16 KB elsewhere.
* No RabbitMQ yet. The relay is RG-012.

## 19. Acceptance criteria
* 202 is returned only after commit. If the database is down, the response is 503 and nothing is half-written.
* Same key + same body → identical response, with no new rows. Same key + different body → 409.
* Concurrent duplicates (8 parallel requests, same key) → exactly one event.
* An event with no matching subscriptions → 202 with zero deliveries.
* The tenant filter applies to events and deliveries; cross-tenant reads return 404.
* Tests: Testcontainers integration tests for all of the above, plus unit tests for request hashing.

## 20. Warnings for the next agent
* *Proposed* ADRs are not approvals.
* No cloud accounts, paid resources or domains without asking.
* Don't commit or delete `logo-ideas/`.
* The worker must not poll the database constantly (ARCHITECTURE §9.3a).
* Never weaken `TreatWarningsAsErrors`. Fix the warning instead.
* xunit v3 analyzers require `TestContext.Current.CancellationToken` on async calls.
* `docker compose down -v` deletes all local data.

## 21. Links
[ARCHITECTURE](ARCHITECTURE.md) · [DECISIONS](DECISIONS.md) · [SERVICE_CATALOG](SERVICE_CATALOG.md) · [DEPLOYMENT](DEPLOYMENT.md) · [TEST_RESULTS](TEST_RESULTS.md) · [KNOWN_LIMITATIONS](KNOWN_LIMITATIONS.md) · [TROUBLESHOOTING](TROUBLESHOOTING.md)
