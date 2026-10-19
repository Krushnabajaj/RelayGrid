# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-20 (main session, after the performance baseline). The parallel branches are finished but **not merged**; the owner has not yet answered the merge question. See §5 and §18.

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**M1 complete; M3 hardening and M4 observability done on `main`;** M7 local packaging (container images) and a first k6 baseline are done. The Gateway (M2), Simulator (RG-017) and web UI (M5/M6) are finished on their own branches, waiting for the owner's approval to merge.

## 3. Current milestone
Merge the parallel branches (owner approval), then the post-merge work in §18.

## 4. Completed on main (verified)
* Planning docs, ADRs (Proposed), design system (Switchboard, provisional) and the owner's final logo (`docs/assets/brand/`).
* Local infrastructure via Compose (Postgres **55432**, RabbitMQ 5672, Redis 6379); schema and role per service.
* **Webhook Service** (5101):
  * endpoints, subscriptions, encrypted signing secrets + rotation;
  * events (idempotent, transactional with outbox);
  * deliveries (list, detail with attempts, replay, cancel);
  * lost-message sweep; stats (`/v1/stats/overview`), `/v1/event-types`;
  * internal dispatch API; concurrent attempt-result consumer (row-locked); Scalar explorer.
* **Job Service** (5102):
  * durable jobs, `SKIP LOCKED` claims, leases + fencing, recovery;
  * per-endpoint concurrency limit (default 4);
  * backoff with jitter, dead-letter, cancel;
  * signed SSRF-guarded delivery, heartbeats, tested drain;
  * jobs, workers and `/v1/stats/queue` APIs.
* **Shared libraries:** Contracts, Messaging (RabbitMQ, outbox relay with batched confirms, inbox consumers with per-consumer concurrency), Outbound (SSRF guard, Standard Webhooks), Observability (OpenTelemetry, correlation ids).
* **Observability:** Compose profile `observability` (Grafana LGTM 0.37.0, phone-home and plugin downloads off) with a provisioned dashboard; `start-local.sh --observability`.
* **Containers:** `infrastructure/docker/service.Dockerfile` + Compose profile `app`, verified end to end.
* **Performance:** k6 baseline; four bottlenecks found and fixed ([PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md)).
* **Tests:** 279 pass. See [TEST_RESULTS.md](TEST_RESULTS.md).

## 5. In progress elsewhere (not on main yet)
| Session | Branch (local worktree) | Scope | Merge notes |
|---|---|---|---|
| `web-dashboard` | `…web-dashboard` | `src/Web`: React + Vite 6 (Node 20 compatible) dashboard + landing page | Writes `docs/worklog/web.md`. The Deliveries/Jobs pages can now use the real APIs that landed on main |
| `failure-simulator` | `…failure-simulator` | `src/Services/FailureSimulator` (5103), schema `simulator` | Writes `docs/worklog/simulator.md`. Has its own Standard Webhooks verifier; consider switching to `RelayGrid.Outbound.StandardWebhooks` after merge. Its tests may reference `WebApplicationFactory<Program>`; main now uses entry-point markers (`WebhookServiceEntryPoint`, `JobServiceEntryPoint`); rename theirs to avoid an ambiguous `Program` |
| `gateway-m2` | `…gateway-m2` | `src/Gateway` (5100) + `src/Services/PolicyService` + `src/BuildingBlocks/RelayGrid.Security` | Writes `docs/worklog/gateway.md`. After merge, the Webhook and Job services must adopt the identity-token verifier and drop `DevTenantFilter` |
Branches are merged only on the owner's say-so. Expect conflicts only in `RelayGrid.slnx`, `Directory.Packages.props`, test csproj/infrastructure and `scripts/setup/init-env.sh` / `.env.example`, which all received additive edits.

## 6. Remaining
[TASK_BOARD.md](TASK_BOARD.md):
* Merge the three branches (needs the owner's OK; see §18).
* Re-run E2E against the real Simulator.
* Adopt Gateway identity tokens in both services.
* Wire the UI to the real APIs.
* More k6 scenarios: many endpoints, slow receivers, Release build, through the Gateway.
* Circuit breaker (post-MVP).
* M6 landing/demo polish.
* M8 docs.

## 7. Repository structure (actual, main)
```
src/BuildingBlocks/{RelayGrid.Contracts, RelayGrid.Messaging, RelayGrid.Outbound, RelayGrid.Observability}
src/Services/WebhookService/RelayGrid.WebhookService      Domain/ Infrastructure/ Api/ (+ .http)
src/Services/JobProcessingService/RelayGrid.JobProcessingService   Domain/ Dispatch/ Delivery/ Infrastructure/ Api/
tests/UnitTests/{WebhookService, JobProcessingService, Outbound, Observability, Architecture}
tests/IntegrationTests/{Infrastructure, WebhookService, Messaging, JobProcessingService, EndToEnd}
tests/PerformanceTests/{ingest.js, stage-lag.sql}
infrastructure/{compose, docker, monitoring}   scripts/{setup, database, demo, development}   docs/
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
SDK 10.0.402 (runtime image aspnet:10.0.13) · EF Core 10.0.13 · Npgsql EF 10.0.3 · RabbitMQ.Client 7.2.2 · OpenTelemetry 1.20.0 · Scalar.AspNetCore 2.17.14 · xunit.v3 4.0.2 · Testcontainers 4.16.0 · images postgres:18.6-alpine, rabbitmq:4.3.6-management-alpine, redis:8.2.2-alpine, grafana/otel-lgtm:0.37.0, grafana/k6:1.3.0.

## 10. Run commands
```bash
bash scripts/development/start-local.sh --observability
```
It brings up Compose (plus Grafana with the flag), applies migrations and starts every service present, logging to `.local/logs`. Grafana: http://127.0.0.1:3000.

```bash
bash scripts/development/stop-local.sh
```
Explorers: http://localhost:5101/scalar and http://localhost:5102/scalar. Call `/v1` with the `X-RelayGrid-Dev-Tenant: <uuid>` header (until the Gateway is adopted). For a demo receiver that stays on this PC, use `http://localhost:5102/health/live`. The services as containers are covered in DEPLOYMENT.md under "Run the services as containers"; load tests in PERFORMANCE_RESULTS.md.

## 11. Test commands
```bash
dotnet test
```
Docker must be running. That's about 1.5 minutes. Integration tests use fake DNS; nothing leaves the machine.

## 12. Test results / known failures
279/279 (2026-10-20). No known failures.

## 13. Database migrations
* webhooks: InitialEndpointsAndSubscriptions, AddEventsDeliveriesOutbox, AddInboxAndOutboxTracing, AddSigningSecretsAndAttempts.
* jobs: InitialJobs, AddJobTraceParent, AddJobEndpoint.

All are applied by start-local.sh, or by the `*-migrate` containers in the `app` profile.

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
1. **Owner decision:** merge the three branches. The verified trial merge is `refs/heads/integration-check` (worktree `.claude/worktrees/integration-check`). It was verified at **cc97622**: 572 .NET + 71 web tests. **Main has moved since** (the performance work), so merge main into `integration-check` again and re-run every test before fast-forwarding main. Expect conflicts in `MessagePublisher.cs`/`MessageConsumer.cs` only if a branch touched them.
2. After merging: point an E2E class at the real Simulator; adopt the Gateway identity token in both services and drop `DevTenantFilter`; add the Simulator and Gateway to the `app` Compose profile; wire the UI's Deliveries/Jobs pages to the real APIs.
3. More k6 scenarios (PERFORMANCE_RESULTS.md, "Not measured yet").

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
* **The Job Service really delivers.** Demo and test endpoints must point at a local receiver (`http://localhost:5102/health/live`, the Simulator, or a test stub with fake DNS), never at external hosts. A stale tour once caused DNS lookups for `*.example.com` (TEST_RESULTS.md).
* Keep the Grafana privacy settings in `docker-compose.yml`. Run k6 with `K6_NO_USAGE_REPORT=true`.
* Images are pinned to exact tags; `# syntax=` lines in Dockerfiles would pull an unpinned frontend image.

## 21. Links
[ARCHITECTURE](ARCHITECTURE.md) · [DECISIONS](DECISIONS.md) · [SERVICE_CATALOG](SERVICE_CATALOG.md) · [DEPLOYMENT](DEPLOYMENT.md) · [TEST_RESULTS](TEST_RESULTS.md) · [KNOWN_LIMITATIONS](KNOWN_LIMITATIONS.md) · [TROUBLESHOOTING](TROUBLESHOOTING.md)
