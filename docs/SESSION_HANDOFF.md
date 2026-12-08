# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-20 (main session). The three parallel branches are merged into the main working folder **as uncommitted changes**: the owner asked for **no git commits** from now on. See §20.

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**MVP complete locally.** All five modules are built, merged and wired together: Gateway (Gatekeeper), Webhook Service (HookRelay), Job Service (TaskForge), Failure Simulator (APIForge), observability (TracePilot), plus the dashboard with a guided demo. Public deployment is not planned (the owner keeps everything on this PC).

## 3. Current milestone
M8 hardening and polish: see §6 and the MVP acceptance table in IMPLEMENTATION_STATUS.md (all 🟩 except setup from a clean checkout and CI on GitHub, both 🟨 for reasons outside the code).

## 4. Completed on main (verified)
* Everything listed in IMPLEMENTATION_STATUS.md as 🟩. In short:
  * **Gateway** (5100): API keys, scopes, Redis rate limits, quotas, sandbox tenants, audit log, ES256 identity tokens; serves the dashboard.
  * **Webhook Service** (5101), **Job Service** (5102), **Failure Simulator** (5103). Each takes the tenant from the Gateway's token (`TenantIdentity`); the development header works only with DevAuth and no token.
  * **Dashboard** (`src/Web`): every screen on real data through the Gateway; Simulator pages; guided demo `/app/demo`.
  * **Observability:** one trace across all four services; Grafana dashboard (profile `observability`).
  * **Containers** for all four services (profile `app`).
  * **Performance baseline** ([PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md)).
* **Tests:** 589 .NET (393 unit, 196 integration) + 79 web, all passing.

## 5. In progress elsewhere (not on main yet)
Nothing. The worktree branches (`claude/gateway-m2-…`, `claude/failure-simulator-…`, `claude/web-dashboard-…`, `integration-check`) still exist locally as history. Their content is in the main working folder, uncommitted. Their worklogs are kept in `docs/worklog/`.

## 6. Remaining
* Owner machine: Node 24 (RG-004), then revisit Vite/react-router pins.
* Optional hardening (KNOWN_LIMITATIONS.md):
  * two-key identity rotation;
  * retention for expired sandbox data;
  * protecting the Simulator hook URL;
  * Row-Level Security;
  * a circuit breaker.
* More k6 scenarios: through the Gateway, many endpoints, slow receivers, Release build.
* Accessibility automation (axe/Playwright) when browsers can be installed.

## 7. Repository structure (actual, main)
```
src/Gateway/RelayGrid.Gateway                     Edge/ Proxy/ RateLimiting/ Api/ (+ Policy module below)
src/Services/PolicyService/RelayGrid.Policy       tenants, API keys, policies, audit, sandboxes (schema policy)
src/Services/WebhookService/RelayGrid.WebhookService      Domain/ Infrastructure/ Api/ (+ .http)
src/Services/JobProcessingService/RelayGrid.JobProcessingService   Domain/ Dispatch/ Delivery/ Infrastructure/ Api/
src/Services/FailureSimulator/RelayGrid.FailureSimulator  Domain/ Infrastructure/ Api/ Security/
src/BuildingBlocks/{Contracts, Messaging, Outbound, Observability, Security}
src/Web                                           React dashboard + landing page + guided demo
tests/UnitTests/{WebhookService, JobProcessingService, FailureSimulator, Gateway, Outbound, Observability, Architecture}
tests/IntegrationTests/{Infrastructure, WebhookService, Messaging, JobProcessingService, Simulator, Gateway, EndToEnd}
tests/PerformanceTests/{ingest.js, stage-lag.sql}
infrastructure/{compose, docker, monitoring}   scripts/{setup, database, demo, development}   docs/ (worklog/ = branch histories)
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
* **.NET:** SDK 10.0.402 (runtime image aspnet:10.0.13), EF Core 10.0.13, Npgsql EF 10.0.3, RabbitMQ.Client 7.2.2, YARP 2.3.0, StackExchange.Redis 3.4.5, Microsoft.IdentityModel.JsonWebTokens 8.23.0, OpenTelemetry 1.20.0, Scalar.AspNetCore 2.17.14.
* **.NET tests:** xunit.v3 4.0.2, Testcontainers 4.16.0.
* **Web:** React 19.3.1, react-router 7.18.4, TanStack Query 5.104.5, Vite 6.4.4, Vitest 3.2.7 (Node 20.16).
* **Images:** postgres:18.6-alpine, rabbitmq:4.3.6-management-alpine, redis:8.2.2-alpine, grafana/otel-lgtm:0.37.0, grafana/k6:1.3.0, node:20.18.0-alpine (build stage).

## 10. Run commands
```bash
bash scripts/development/start-local.sh --observability
```
It brings up Compose (plus Grafana with the flag), applies migrations, builds the dashboard and starts all four services, logging to `.local/logs`.

* **Open:** http://localhost:5100, the dashboard and API. Start with the guided demo.
* **Grafana:** http://127.0.0.1:3000.

```bash
bash scripts/development/stop-local.sh
```
* **Explorers:** :5100/scalar (Gateway), :5101–5103/scalar (services, development header).
* **Demo receivers** must stay on this PC: the Simulator, or `http://localhost:5102/health/live`.
* **Containers instead:** DEPLOYMENT.md, "Run the services as containers". The state left running at the end of this session is noted in §15.

## 11. Test commands
```bash
dotnet test
```
Docker must be running. That's about 1.5 minutes. Integration tests use fake DNS; nothing leaves the machine.

## 12. Test results / known failures
589/589 .NET and 79/79 web (2026-10-20). No known failures. One order-dependent test (SchemaOwnershipTests) was fixed this session.

## 13. Database migrations
* webhooks: InitialEndpointsAndSubscriptions, AddEventsDeliveriesOutbox, AddInboxAndOutboxTracing, AddSigningSecretsAndAttempts.
* jobs: InitialJobs, AddJobTraceParent, AddJobEndpoint.
* policy: InitialPolicySchema.
* simulator: InitialScenarios.

They are applied by each service's `migrate` command, which `start-local.sh` and the `*-migrate` containers run.

## 14. Environment (owner's machine)
* Windows 11 + Git Bash (use `MSYS_NO_PATHCONV=1` for container paths).
* Docker Desktop per-user install.
* The owner's own PostgreSQL is on 5432: **never connect to it**. Design-time factories use 55432.
* Node 20.16 (the web session uses Vite 6 for compatibility).
* The folder is in OneDrive's synced Desktop (Q5, owner's setting).
* Run dotnet with `DOTNET_CLI_TELEMETRY_OPTOUT=1`.

## 15. Deployment status
Nothing is deployed and there is no git remote: **the owner requires that nothing leaves this PC.** At the end of this session the stack was left running **as containers** (Compose profiles `app` + `observability`; restart policy `unless-stopped`). Stop them with:

```bash
docker compose -f docker-compose.yml -f infrastructure/compose/app.yml --profile app --profile observability stop
```

## 16. Blockers / open owner decisions
* None blocking.
* Q2 (cloud hosting) and Q4 (licence) only matter if the owner ever publishes.
* Q5: the project still lives in OneDrive.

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
Ask the owner which of §6 to do next. Without an answer, start with more k6 scenarios through the Gateway (PERFORMANCE_RESULTS.md "Not measured yet"): they exercise the newest code path, and no measurements exist for it yet.

## 19. Acceptance criteria
* `dotnet test` and `npx vitest run` (in src/Web) stay green.
* The guided demo recovers (503, 503, 200; 0 rejected signatures) on both the host stack and the containers.
* New measurements are recorded in PERFORMANCE_RESULTS.md with the command used.

## 20. Warnings for the next agent
* **Nothing may leave this PC:** no remotes, pushes, publishing, cloud accounts or uploading tools.
* **No git commits** (owner's instruction, 2026-10-20). All work since then is uncommitted in the working folder; record changes in CHANGELOG.md. Never delete `logo-ideas/`.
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
