# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-20 (main session, after RG-018). Parallel sessions are still running on their own branches; see §5.

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**M1 vertical slice: functionally complete** on `main`. M2 (Gateway), the Simulator (RG-017) and the web UI (M5/M6) are being built in parallel worktree sessions.

## 3. Current milestone
Integration of the parallel branches (§5), then M3 hardening and M4 observability.

## 4. Completed on main (verified)
* Planning docs, ADRs (Proposed), design system (Switchboard, provisional) and the owner's final logo (`docs/assets/brand/`).
* Local infrastructure via Compose (Postgres **55432**, RabbitMQ 5672, Redis 6379); schema and role per service.
* **Webhook Service** (5101):
  * endpoints, subscriptions, encrypted signing secrets + rotation;
  * events (idempotent, transactional with outbox);
  * deliveries (list, detail with attempts, replay, cancel);
  * internal dispatch API; attempt-result consumer; Scalar explorer.
* **Job Service** (5102):
  * durable jobs, `SKIP LOCKED` claims, leases + fencing, recovery;
  * backoff with jitter, dead-letter, cancel;
  * signed SSRF-guarded delivery, heartbeats, jobs/workers API.
* **Shared libraries:** Contracts (messages), Messaging (RabbitMQ, outbox relay, inbox consumer, AfterCommit), Outbound (SSRF guard, Standard Webhooks).
* **Tests:** 248 pass, including six end-to-end pipeline scenarios. See [TEST_RESULTS.md](TEST_RESULTS.md).
* **Scripts:** `scripts/development/start-local.sh` / `stop-local.sh`.

## 5. In progress elsewhere (not on main yet)
| Session | Branch (local worktree) | Scope | Merge notes |
|---|---|---|---|
| `web-dashboard` | `…web-dashboard` | `src/Web`: React + Vite 6 (Node 20 compatible) dashboard + landing page | Writes `docs/worklog/web.md`. The Deliveries/Jobs pages can now use the real APIs that landed on main |
| `failure-simulator` | `…failure-simulator` | `src/Services/FailureSimulator` (5103), schema `simulator` | Writes `docs/worklog/simulator.md`. Has its own Standard Webhooks verifier; consider switching to `RelayGrid.Outbound.StandardWebhooks` after merge. Its tests may reference `WebApplicationFactory<Program>`; main now uses entry-point markers (`WebhookServiceEntryPoint`, `JobServiceEntryPoint`); rename theirs to avoid an ambiguous `Program` |
| `gateway-m2` | `…gateway-m2` | `src/Gateway` (5100) + `src/Services/PolicyService` + `src/BuildingBlocks/RelayGrid.Security` | Writes `docs/worklog/gateway.md`. After merge, the Webhook and Job services must adopt the identity-token verifier and drop `DevTenantFilter` |
Branches are merged only on the owner's say-so. Expect conflicts only in `RelayGrid.slnx`, `Directory.Packages.props`, test csproj/infrastructure and `scripts/setup/init-env.sh` / `.env.example`, which all received additive edits.

## 6. Remaining
[TASK_BOARD.md](TASK_BOARD.md):
* merge the three branches;
* re-run E2E against the real Simulator;
* RG-019 correlation ids and structured logs;
* M3 hardening (lost-message sweep, drain test, per-endpoint concurrency/circuit breaker);
* M4 OpenTelemetry;
* M5/M6 UI completion;
* M7 local "deployment" packaging (Dockerfiles, full Compose) and k6;
* M8 docs.

## 7. Repository structure (actual, main)
```
src/BuildingBlocks/{RelayGrid.Contracts, RelayGrid.Messaging, RelayGrid.Outbound}
src/Services/WebhookService/RelayGrid.WebhookService      Domain/ Infrastructure/ Api/ (+ .http)
src/Services/JobProcessingService/RelayGrid.JobProcessingService   Domain/ Dispatch/ Delivery/ Infrastructure/ Api/
tests/UnitTests/{WebhookService, JobProcessingService, Outbound, Architecture}
tests/IntegrationTests/{Infrastructure, WebhookService, Messaging, JobProcessingService, EndToEnd}
scripts/{setup, database, demo, development}   infrastructure/compose   docs/
```

## 8. Decisions made
* Accepted: Switchboard (provisional); the owner's raster logo (final).
* **ADR-0002/0007/0008/0009** are treated as accepted for the build, per the owner's "complete the whole project" instruction. ADRs are still formally *Proposed* in DECISIONS.md.
* Implementation decisions recorded in code and docs:
  * jobs carry delivery id, generation and retry policy as typed columns rather than a generic JSON payload;
  * outbox payload is `json`;
  * EF Core 10 named query filters (Tenant, SoftDelete);
  * the internal dispatch API uses a shared internal token until Gateway identity tokens are adopted;
  * the webhook envelope is `{id, type, occurredAt, data}` with the payload spliced verbatim.

## 9. Technologies and versions
SDK 10.0.402 · EF Core 10.0.13 · Npgsql EF 10.0.3 · RabbitMQ.Client 7.2.2 · Scalar.AspNetCore 2.17.14 · xunit.v3 4.0.2 · Testcontainers 4.16.0 (PostgreSql, RabbitMq) · images postgres:18.6-alpine, rabbitmq:4.3.6-management-alpine, redis:8.2.2-alpine.

## 10. Run commands
```bash
bash scripts/development/start-local.sh
```
It brings up Compose, applies migrations and starts every service present, logging to `.local/logs`.

```bash
bash scripts/development/stop-local.sh
```
Explorers: http://localhost:5101/scalar and http://localhost:5102/scalar. Call `/v1` with the `X-RelayGrid-Dev-Tenant: <uuid>` header (until the Gateway lands).

## 11. Test commands
```bash
dotnet test
```
Docker must be running. That's about 1.5 minutes. Integration tests use fake DNS; nothing leaves the machine.

## 12. Test results / known failures
248/248 (2026-10-20). No known failures.

## 13. Database migrations
* webhooks: InitialEndpointsAndSubscriptions, AddEventsDeliveriesOutbox, AddInboxAndOutboxTracing, AddSigningSecretsAndAttempts.
* jobs: InitialJobs.

All are applied to local Compose by start-local.sh.

## 14. Environment (owner's machine)
* Windows 11 + Git Bash (use `MSYS_NO_PATHCONV=1` for container paths).
* Docker Desktop per-user install.
* The owner's own PostgreSQL is on 5432: **never connect to it**. Design-time factories use 55432.
* Node 20.16 (the web session uses Vite 6 for compatibility).
* The folder is in OneDrive's synced Desktop (Q5, owner's setting).
* Run dotnet with `DOTNET_CLI_TELEMETRY_OPTOUT=1`.

## 15. Deployment status
Nothing is deployed and there is no git remote: **the owner requires that nothing leaves this PC.** "Deployment" in this project means the local Compose stack.

## 16. Blockers / open owner decisions
* Merging the parallel branches (owner approval).
* Q4 licence (only relevant if the owner ever publishes).
* Q5 OneDrive.

## 17. Relevant files
| File | Responsibility |
|---|---|
| src/.../JobProcessingService/Dispatch/JobStore.cs | Claim, fenced completion, recovery, cancel: the correctness core |
| src/.../JobProcessingService/Dispatch/Dispatcher.cs | Worker loop, drain, heartbeats |
| src/.../JobProcessingService/Delivery/WebhookDeliveryExecutor.cs | One attempt: spec → sign → send → classify |
| src/BuildingBlocks/RelayGrid.Messaging/* | Outbox relay, consumer with inbox, AfterCommit |
| src/BuildingBlocks/RelayGrid.Outbound/* | SSRF guard, Standard Webhooks |
| src/.../WebhookService/Api/DeliveriesApi.cs, InternalApi.cs | History, replay, cancel; dispatch spec |
| tests/IntegrationTests/EndToEnd/DeliveryPipelineTests.cs | The vertical slice end to end |

## 18. Next recommended task
When the parallel sessions report back: review each branch's worklog and diff, then ask the owner to approve merging `refs/heads/<prefix>failure-simulator`, `…gateway-m2` and `…web-dashboard` into main. After merging:
1. Point DeliveryPipelineTests (or a new E2E class) at the real Simulator.
2. Adopt the Gateway identity token in both services.
3. Wire the web UI's Deliveries/Jobs pages to the real APIs.

## 19. Acceptance criteria
* `dotnet test` and `npm test` both green after merging.
* E2E passes with the Simulator.
* A request through the Gateway (API key) creates an endpoint, sends an event and shows the delivery's attempts in the UI.

## 20. Warnings for the next agent
* **Nothing may leave this PC:** no remotes, pushes, publishing, cloud accounts or uploading tools.
* Stage files by path; never `git add -A` at the root. Never commit or delete `logo-ideas/`.
* Never connect to `localhost:5432` (the owner's PostgreSQL).
* No bare `IgnoreQueryFilters()` in public API code (an architecture test enforces this).
* The dispatcher and outbox relay must not poll the database constantly.
* Never weaken `TreatWarningsAsErrors`.
* `docker compose down -v` deletes all local data.

## 21. Links
[ARCHITECTURE](ARCHITECTURE.md) · [DECISIONS](DECISIONS.md) · [SERVICE_CATALOG](SERVICE_CATALOG.md) · [DEPLOYMENT](DEPLOYMENT.md) · [TEST_RESULTS](TEST_RESULTS.md) · [KNOWN_LIMITATIONS](KNOWN_LIMITATIONS.md) · [TROUBLESHOOTING](TROUBLESHOOTING.md)
