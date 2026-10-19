# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-20 (end of session 1, after RG-011)

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**M1 vertical slice, started.** The first service exists and is tested.

## 3. Current milestone
M1 (RG-010 to RG-020). RG-010 and RG-011 are done. Next is RG-012.

## 4. Completed (verified)
* Planning docs and ten *Proposed* ADRs.
* Design: **A "Switchboard"**, accepted provisionally ([DESIGN_SYSTEM.md](DESIGN_SYSTEM.md)). Logo: the owner's "Layered Processing Chip" artwork is final (commit c671ec5, assets in `docs/assets/brand/`). `logo-ideas/` is untracked on purpose.
* Local infrastructure via Compose (PostgreSQL 18.6 on **55432**, RabbitMQ 4.3.6, Redis 8.2.2). Schema and role isolation passes 28/28.
* **Webhook Service (RG-010):** endpoint CRUD and subscriptions, URL policy, Problem Details, body limits, health checks.
* **Webhook Service (RG-011):** `POST /v1/events` writes event + deliveries + outbox messages in one transaction; idempotency keys (replay, 409, concurrent-safe); 503 when the DB is down; event list and detail; delivery state machine. Local API explorer at `/scalar` (no outbound requests) and `scripts/demo/webhook-service-tour.sh`. **174 tests pass** (128 unit, 46 integration). See [TEST_RESULTS.md](TEST_RESULTS.md).

## 5. Partially implemented
* CI workflow `.github/workflows/ci.yml`: written and its steps pass locally, but **it has never run on GitHub** (no remote yet).
* Tenant isolation: the data layer is done, but the tenant comes from the dev-only header `X-RelayGrid-Dev-Tenant` until M2.

## 6. Remaining
[TASK_BOARD.md](TASK_BOARD.md): RG-012 → RG-020, then M2+.

## 7. Repository structure (actual)
```
RelayGrid.slnx  Directory.Build.props  Directory.Packages.props  global.json  dotnet-tools.json
docker-compose.yml  .env.example  .github/workflows/ci.yml
src/Services/WebhookService/RelayGrid.WebhookService/
    Domain/          WebhookEndpoint, Subscription, WebhookEvent, Delivery + DeliveryState (state machine), EventStatus, Idempotency, EndpointUrlPolicy, BlockedAddressRanges, PrefixedId, EventTypeName, RetryPolicyName, DbTime
    Infrastructure/  WebhooksDbContext (tenant query filters), OutboxMessage, IntegrationMessages (DeliveryRequestedV1), TenantContext, DatabaseConnection, Migrations/
    Api/             EndpointsApi, EventsApi, Contracts, EventContracts, Cursor, DevTenantFilter, DevTenantOpenApi, RequestBodyLimit, BadRequestExceptionHandler, DatabaseUnavailableExceptionHandler
    Program.cs       (supports `-- migrate`; /scalar explorer in Development)
    RelayGrid.WebhookService.http   IDE request walkthrough
tests/UnitTests/            (no Docker needed)
tests/IntegrationTests/     Infrastructure/DatabaseFixture + WebhookServiceFactory (Testcontainers)
scripts/ (setup, database, demo/webhook-service-tour.sh)  infrastructure/  docs/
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
SDK 10.0.402 · EF Core 10.0.13 · Npgsql EF 10.0.3 · EFCore.NamingConventions 10.0.1 · Microsoft.AspNetCore.OpenApi 10.0.13 · xunit.v3 4.0.2 · Testcontainers.PostgreSql 4.16.0 · Mvc.Testing 10.0.13 · Scalar.AspNetCore 2.17.14 (Development-only explorer) · dotnet-ef 10.0.13 (local tool). Images: postgres:18.6-alpine, rabbitmq:4.3.6-management-alpine, redis:8.2.2-alpine.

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
The service listens on http://localhost:5101. Send the `X-RelayGrid-Dev-Tenant: <uuid>` header on `/v1` calls. The API explorer is at http://localhost:5101/scalar. For a narrated tour, run `bash scripts/demo/webhook-service-tour.sh`.

## 11. Test commands
```bash
dotnet test
```
Docker must be running. `bash scripts/database/verify-isolation.sh` checks the Compose database.

## 12. Test results / known failures
174/174 pass (2026-10-20). No known failures.

## 13. Database migrations
`webhooks`: `20261019182748_InitialEndpointsAndSubscriptions`, `20261019184440_AddEventsDeliveriesOutbox`. Both are applied to local Compose. Other schemas are empty.

## 14. Environment (owner's machine)
* Windows 11 with Git Bash. Use `MSYS_NO_PATHCONV=1` when passing container paths to `docker exec`.
* Docker Desktop is a per-user install at `%LOCALAPPDATA%\Programs\DockerDesktop`. It must be running for the integration tests.
* The owner's own PostgreSQL occupies port 5432. Don't touch it.
* Node.js 20.16 is end-of-life. Upgrade to Node 24 before frontend work (M5).
* k6 and `gh` are not installed. The project is under OneDrive (Q5).

## 15. Deployment status
Not deployed. There is no git remote. **The owner requires that nothing leaves their PC:** don't add remotes, push, publish, or use services that upload code or data. .NET CLI telemetry is turned off per command with `DOTNET_CLI_TELEMETRY_OPTOUT=1`.

## 16. Blockers / open owner decisions
Q2 (hosting), Q3 (sandbox tenants; needed by M2), Q4 (licence; needed before any public push), Q5 (OneDrive: the folder is inside OneDrive's synced Desktop; this is the owner's setting). The logo is decided (owner's artwork).

## 17. Relevant files
| File | Responsibility |
|---|---|
| src/.../Api/EndpointsApi.cs | v1 endpoint and subscription routes |
| src/.../Api/EventsApi.cs | Event acceptance (single transaction, idempotency), list, detail |
| src/.../Domain/DeliveryState.cs | Delivery state machine: the only allowed transitions |
| src/.../Infrastructure/OutboxMessage.cs, IntegrationMessages.cs | Outbox rows and the `delivery.requested` v1 contract |
| src/.../Infrastructure/WebhooksDbContext.cs | Schema, mappings, tenant query filters |
| tests/IntegrationTests/Infrastructure/* | Container plus in-memory host used by every integration test |
| docs/KNOWN_LIMITATIONS.md | What is incomplete or simplified |

## 18. Next recommended task
**RG-012: outbox relay to RabbitMQ.**
* Create `src/BuildingBlocks/RelayGrid.Contracts`: move `DeliveryRequestedV1` there and add `DeliveryAttemptCompletedV1`.
* Create `src/BuildingBlocks/RelayGrid.Messaging`: RabbitMQ.Client 7.x connection, a publisher with publisher confirms, and topology (exchange `relaygrid.webhooks`, queue `jobs.delivery-requested`, dead-letter exchange).
* Add an `OutboxRelay` `BackgroundService` to the Webhook Service:
  * it is woken in-process after each commit, plus a long safety sweep (ARCHITECTURE §9.3a, **no tight polling**);
  * it claims rows with `FOR UPDATE SKIP LOCKED`, publishes, and sets `published_at` only after the confirm.
* Add RabbitMQ settings to `appsettings.Development.json` (password from `RABBITMQ_PASSWORD`).

## 19. Acceptance criteria
* An accepted event's `delivery.requested` messages arrive in the queue (Testcontainers RabbitMQ).
* With RabbitMQ stopped, events are still accepted (202). Messages are published after it returns.
* A simulated crash between publish and mark yields a duplicate message, never a lost one.
* Two relay instances publish each message at least once and don't block each other.
* An idle relay issues no queries between safety sweeps.
* Readiness stays healthy when RabbitMQ is down; the relay reports degraded.

## 20. Warnings for the next agent
* **Nothing may leave the owner's PC:** no git remotes or pushes, no publishing, no tools that upload code.
* *Proposed* ADRs are not approvals.
* No cloud accounts, paid resources or domains without asking.
* Don't commit or delete `logo-ideas/`.
* **Stage files by path** (`git add src/... tests/... docs/X.md`), never `git add -A`. Other sessions may be writing files in the same folder: commit e852a48 picked up half-written brand assets that way, and c671ec5 completed them.
* The worker must not poll the database constantly (ARCHITECTURE §9.3a).
* Never weaken `TreatWarningsAsErrors`. Fix the warning instead.
* xunit v3 analyzers require `TestContext.Current.CancellationToken` on async calls.
* `docker compose down -v` deletes all local data.

## 21. Links
[ARCHITECTURE](ARCHITECTURE.md) · [DECISIONS](DECISIONS.md) · [SERVICE_CATALOG](SERVICE_CATALOG.md) · [DEPLOYMENT](DEPLOYMENT.md) · [TEST_RESULTS](TEST_RESULTS.md) · [KNOWN_LIMITATIONS](KNOWN_LIMITATIONS.md) · [TROUBLESHOOTING](TROUBLESHOOTING.md)
