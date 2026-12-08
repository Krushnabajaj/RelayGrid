# Changelog

Meaningful changes, newest first. Each entry: date, milestone, affected areas, what and why, tests, docs, migration/config impact.

## 2026-12-08 · Release prep · Published on GitHub under the MIT licence

* **Affected:** `LICENSE` (new), `.github/workflows/ci.yml`, `src/Web/vite.config.ts`, README, DECISIONS (Q4, Q5), KNOWN_LIMITATIONS, TEST_RESULTS.
* **What:** the uncommitted Gateway, Simulator and dashboard work (entries below) is now committed. The owner chose MIT (Q4) and to publish. CI gains a dashboard job (Node 22: typecheck, tests, build). The web tests now turn off Node's own `localStorage` (Node 25+), which hid jsdom's and failed all 79 tests on Node 26.
* **Tests:** 596 .NET (400 unit, 196 integration) and 79 web, all passing on macOS arm64 with .NET SDK 10.0.404, Docker 29.9 and Node 22 and 26.

## 2026-10-24 · Fix · Gateway: a cancelled Redis command now falls back instead of failing the request

* **Affected:** `src/Gateway/RelayGrid.Gateway/Redis/RedisFailures.cs` (new), `RateLimiter.cs`, `DailyEventQuota.cs`, `RedisKeyRevocationBus.cs`, `RedisHealthCheck.cs`; test `RedisFailuresTests` in `tests/UnitTests/Gateway/TokenBucketTests.cs`.
* **What:** the five Redis callers treated only `RedisException` and `TimeoutException` as "use the in-process fallback". In the seconds around a reconnect the driver can surface a command as `TaskCanceledException`, which escaped to the exception handler as a 500. One shared rule (`RedisFailures.IsTransient`) now covers all three, so they can't drift apart again.
* **Why:** found during the owner's first walkthrough. Docker had just been restarted, the owner clicked *Run the demo* about a second after "Redis connection restored", and `POST /v1/sandbox` answered 500. Reading the Gateway log pointed straight at it.
* **Tests:** 7 new unit tests (driver exceptions, timeouts and cancellations are transient; programming errors are not). Gateway suites: 112 unit, 57 integration, all passing. No commit, per the owner's instruction.

## 2026-10-20 · M2/M5/M6 · Gateway, Simulator and dashboard merged and wired together; guided demo

* **How it landed:** the three parallel branches (`gateway-m2`, `failure-simulator`, `web-dashboard`, verified together on the trial branch `integration-check`) were brought into the main working folder with `git merge --squash`, **without a commit**. The owner asked for no commits from now on; this entry stands in for the commit message. Worklogs: docs/worklog/gateway.md, simulator.md, web.md.
* **Affected:** new `src/Gateway` + `src/Services/PolicyService` (Gatekeeper), `src/Services/FailureSimulator` (APIForge), `src/BuildingBlocks/RelayGrid.Security`, `src/Web` (dashboard), and their tests (from the branches). Changed after the merge: all three services' tenant filters, Gateway hosting and observability, the Web auth layer and new pages, `start-local.sh`, `infrastructure/compose/app.yml`, a new `infrastructure/docker/gateway.Dockerfile`, docs.
* **What changed after the merge:**
  * **Identity tokens end to end.** The Webhook Service, Job Service and Simulator take the tenant for every `/v1` route from the Gateway's ES256 identity token (`TenantIdentity` in `RelayGrid.Security`; `TenantFilter` replaces `DevTenantFilter`). A present but invalid token is a 401 even with a development header. The header works only with `DevAuth:Enabled` (Development) and no token. A service fails at start-up without a public key, unless DevAuth is on. The Gateway no longer forwards the development header.
  * **Gateway:** OpenTelemetry (its rate-limit meter included), so a trace now starts at the edge. One event is a single trace across all four services, Gateway → Webhook → Job → Simulator. The Gateway serves the built dashboard (`Gateway:WebRoot`), so http://localhost:5100 is both UI and API. Added the missing `GET /v1/event-types` route.
  * **Simulator:** OpenTelemetry and correlation ids; a bounded connection pool (same rule as the other services, also applied to the Policy module).
  * **Dashboard:**
    * It calls only the Gateway, with an API key held in `sessionStorage`. "Start a sandbox" creates a key, or one can be pasted.
    * New **Simulator** pages: scenarios, and the expected-versus-actual report with signature checks.
    * New **guided demo** (`/app/demo`): sandbox → endpoint → scenario that fails twice → event → live attempt timeline → the Simulator's report. Reruns replace the previous demo endpoint.
    * A 429 is retried after `Retry-After`.
    * The landing page, architecture page and Overview reflect what is built.
  * **Containers:** the Simulator and Gateway (with the dashboard, built in a pinned Node stage) join the `app` profile. Hook URLs use the Compose service name. The build cache mounts use `sharing=locked`: parallel image builds had corrupted one another's NuGet restores.
  * **`start-local.sh`:** starts all four services, builds the dashboard (`--no-web` skips it), reports migration failures instead of ignoring them, and accepts flags in any order.
* **Fixes found on the way:**
  * the schema-ownership test failed when the Gateway's tests had migrated the `policy` schema first (order-dependent);
  * the demo watched the wrong delivery when earlier demo endpoints shared the tenant.
* **Tests:**
  * 589 .NET (393 unit, 196 integration) and 79 web, all passing.
  * New: `TenantIdentityTests` (5), `The_failure_simulator_verifies_each_signed_retry_and_reports_what_it_expected` (the real Simulator on a socket, verifying the Job Service's signatures), Simulator and demo page tests, session and client tests.
  * Every integration-test client now calls with a signed identity token.
* **Config impact:**
  * `.env` needs `RG_IDENTITY_PRIVATE_KEY` / `RG_IDENTITY_PUBLIC_KEY`; `init-env.sh --add-missing` writes them, and `start-local.sh` runs it.
  * New setting `Gateway:WebRoot`.
  * New migrations `InitialPolicySchema` (policy) and `InitialScenarios` (simulator), applied by each service's `migrate` command.

## 2026-10-20 · M3/M4/M7 · Performance baseline, four throughput fixes, local Grafana, containers

* **Affected:** `RelayGrid.Messaging` (publisher, outbox relay, consumer, connection), `RelayGrid.Observability` (histogram buckets), both services (`DatabaseConnection`, `Program.cs`), `AttemptCompletedHandler`, `docker-compose.yml` (profile `observability`), `infrastructure/monitoring/`, `infrastructure/docker/service.Dockerfile`, `infrastructure/compose/app.yml`, `.dockerignore`, `scripts/development/start-local.sh --observability`, `tests/PerformanceTests/`, tests, docs.
* **What:**
  * **k6 baseline** (`tests/PerformanceTests/ingest.js`, `stage-lag.sql`), recorded in PERFORMANCE_RESULTS.md. The first run accepted 100 events/s comfortably, but delivery finished 56 s after the load stopped.
  * **Batched publisher confirms.** The outbox relay sends a batch, then awaits all its confirms; before, it waited out one confirm per message, about 59 messages/s. Relay lag fell from 28 s to 63 ms (p50).
  * **Concurrent consumers.** Concurrency is now set per consumer: 8 for job creation and 8 for attempt results. The result handler locks the delivery row (`FOR UPDATE`), so concurrent results for one delivery can't race.
  * **Bounded connection pools.** Each service defaults to a pool of 30 unless the connection string sets one. Before, a tuned run exhausted PostgreSQL's 100 connections.
  * **Histogram buckets per unit.** OpenTelemetry's defaults showed a 30 ms claim lag as 4.75 s.
  * **Local Grafana.** `grafana/otel-lgtm:0.37.0` under the Compose profile `observability`, with a provisioned *RelayGrid — Delivery overview* dashboard. Grafana analytics, update checks, news, external snapshots and plugin pre-install are all off; the image otherwise downloads `grafana-llm-app` at start. `start-local.sh --observability` wires the services to it with a 10 s metric interval.
  * **Container images.** One non-root Dockerfile for every .NET service, pinned SDK and runtime, with a NuGet cache mount. The `app` Compose profile runs migrations, then both services.
  * **Also on main since the last entry:** a lost-message sweep re-requests deliveries stuck in `pending` (b53ddde); drain-on-shutdown tests (b53ddde); stats APIs for the dashboard (06a4155); OpenTelemetry traces, metrics, logs and correlation ids, RG-019 (dea104b); the event types API (13c70d6); the per-endpoint concurrency limit (477d3b5).
* **Why:** brief §12 (performance evidence) and M4/M7. Measuring found real limits that functional tests could not.
* **Tests:** new `RabbitMqPublisherTests` (order kept; one unroutable message fails alone), `A_burst_of_events_is_delivered_exactly_once_each`, `AttemptResultsTests` (out-of-order concurrent results), `DatabaseConnectionTests`, and a histogram-bucket test. The full suite passes; see TEST_RESULTS.md.
* **Config/migration impact:**
  * No migrations.
  * New optional settings: `Worker:MaxConcurrentPerEndpoint` and `OTEL_METRIC_EXPORT_INTERVAL`.
  * Connection strings without `Maximum Pool Size` now get 30.
  * `IMessagePublisher` gained `PublishBatchAsync`, with a default implementation, so other implementers compile unchanged.

## 2026-10-20 · M1 · RG-012 to RG-018: the delivery pipeline works end to end

* **Affected:** new `src/BuildingBlocks/RelayGrid.Contracts`, `RelayGrid.Messaging`, `RelayGrid.Outbound`; new `src/Services/JobProcessingService` (port 5102, schema `jobs`); Webhook Service (signing secrets, internal dispatch API, deliveries API, attempt consumer, named query filters); `scripts/development/start-local.sh` / `stop-local.sh`; `.env.example` + `init-env.sh --add-missing`; tests; docs. Commits 68612ee, e5b3a3d, e984e93.
* **What:**
  * **Outbox to RabbitMQ.** The outbox relay claims rows with `SKIP LOCKED`, is woken after each commit, sweeps rarely and never polls when idle, and marks a row only after the publisher confirm. Quorum queues with a delivery limit route repeat failures to a dead-letter queue. Consumers are idempotent through the inbox.
  * **Job Service.** Durable jobs with fencing tokens, lease recovery, full-jitter backoff honouring `Retry-After`, dead-lettering, cancellation, heartbeats, and an event-driven dispatcher that drains gracefully on shutdown.
  * **Delivery.** Requests are signed per Standard Webhooks with secrets encrypted at rest and rotatable, and sent through a connect-time SSRF guard with no redirects and capped reads. Every outcome is classified.
  * **Webhook Service.** Attempt history, replay as a new generation, and cancel.
* **Why:** completes the M1 vertical slice (ARCHITECTURE §7–§9) on the critical path, while parallel sessions build the Simulator, Gateway and web UI.
* **Tests:** 248 pass, including six end-to-end pipeline scenarios over a real socket. Details in TEST_RESULTS.md.
* **Fixes during the work:**
  * tenant leak from a bare `IgnoreQueryFilters()`;
  * `jsonb` outbox payloads changed to `json`;
  * microsecond truncation of job times;
  * heartbeat retry after a failed beat;
  * the design-time DbContext was pointing at the owner's PostgreSQL on 5432.
* **Config/migration impact:**
  * New env keys `RG_SECRETS_KEY` and `RG_INTERNAL_TOKEN`; run `bash scripts/setup/init-env.sh --add-missing`.
  * New migrations: `AddInboxAndOutboxTracing` and `AddSigningSecretsAndAttempts` (webhooks), `InitialJobs` (jobs). `start-local.sh` applies them.
  * Endpoints created before this change get a signing secret on first delivery; rotate to see it.

## 2026-10-20 · M1 · RG-011 Durable event acceptance, plus a local API explorer

* **Affected:** Webhook Service `Domain/` (WebhookEvent, Delivery, DeliveryState, EventStatus, Idempotency), `Infrastructure/` (OutboxMessage, IntegrationMessages, DbContext, migration `AddEventsDeliveriesOutbox`), `Api/` (EventsApi, EventContracts, DatabaseUnavailableExceptionHandler, DevTenantOpenApi, RequestBodyLimit), `Program.cs`, `Directory.Packages.props` (Scalar.AspNetCore 2.17.14), tests, `RelayGrid.WebhookService.http`, `scripts/demo/webhook-service-tour.sh`, docs.
* **What:**
  * `POST /v1/events` writes the event, one delivery per matching enabled endpoint (exact type or `*`, de-duplicated) and one `delivery.requested` v1 outbox message per delivery, all in one transaction. It answers 202 only after commit.
  * `Idempotency-Key`: same request → original response replayed (`Idempotent-Replayed: true`); different request → 409; concurrent duplicates → exactly one event.
  * Payload is stored verbatim in a `json` column, so key order and spacing are preserved.
  * `GET /v1/events` (cursor paging, type filter) and `GET /v1/events/{id}` (payload, deliveries, derived status).
  * Delivery state machine with every transition enforced.
  * Unreachable database → 503 + `Retry-After`.
  * Events accept up to 256 KB; other routes keep 16 KB.
  * Development-only API explorer at `/scalar`: assets are local, and telemetry, AI agent, MCP and developer tools are disabled.
* **Why:** RG-011, the durable-acceptance half of the vertical slice. The owner also asked for a way to see and try the system.
* **Tests:** 128 unit + 46 integration = **174 pass**. The tour script and explorer were checked manually; the browser network log showed only localhost.
* **Fixes during the work:** xunit v3 `TheoryDataRow` usage; the schema-ownership test updated for the new tables; the tour script's header filter.
* **Config/migration impact:** run `-- migrate` once (adds `events`, `deliveries`, `outbox`).
* **Privacy check (owner request):** the repo has no git remote, and nothing is pushed anywhere. .NET CLI telemetry is now disabled for agent-run commands. The project folder is inside OneDrive's synced Desktop, which is the owner's setting (Q5).

## 2026-10-20 · Brand · Owner's logo adopted everywhere

* **Affected:** `docs/assets/brand/` (27 generated files, five Relay Path SVGs removed), `docs/DESIGN_SYSTEM.md` §1 and §9, `docs/DECISIONS.md`, `README.md` header.
* **What:** The owner chose their own "Layered Processing Chip" artwork as the final logo, to be used everywhere as the same image. Generated from it by resizing only (Pillow 11.1, Lanczos, auto-crop + 2 % margin):
  * the cropped master;
  * hero and docs widths (1600/1200/800/480/240) in PNG, plus WebP at 480 and above;
  * navbar heights 24–96 px;
  * square icons 16–512 px;
  * a multi-size `favicon.ico`;
  * an `apple-touch-icon` and a 1280×640 social preview on `#0C0D10`.

  Removed the Relay Path SVGs; nothing in `src/` referenced them.
* **Why:** owner decision (DECISIONS.md, 2026-10-20).
* **Verification:** inspected a contact sheet at real pixel sizes on dark and light backgrounds. The logo is clearly legible from about 48 px. At 16 px (favicon) the 2:1 image is about 16×8 px and is not recognisable. The owner accepted this.
* **Note:** commit `e852a48` (RG-010) accidentally included three of these files while they were still being generated, `relaygrid-logo-1600w.webp` among them at 0 bytes. This change commits the complete file.
* **Config impact:** none. The web app (M5) should take icons from `docs/assets/brand/` per DESIGN_SYSTEM.md §9.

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
