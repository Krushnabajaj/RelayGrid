# Changelog

Notable changes, newest first.

## 2026-12-09 · Dependency security updates

* Dependabot alerts turned on. Fixed every open alert in the dashboard's npm packages: react-router 7.18.4 to 7.18.5 (two high-severity issues, shipped code), vite 6.4.4 to 6.4.5, vitest 3.2.7 to 4.1.12 (drops tinypool, which had two critical issues) and ws 8.22.0 to 8.23.1 (test-only).
* The web app now needs Node.js 22.12 or newer (Vitest 4). The Vitest config moves `execArgv` to the top level, as Vitest 4 requires.
* GitHub secret scanning flagged the public Standard Webhooks test vector (`whsec_` prefix) as a Stripe secret; resolved as used in tests.

## 2026-12-08 · Release prep

* Licensed under **MIT** (`LICENSE`).
* **GitHub Actions CI** (`.github/workflows/ci.yml`) on every push to `main` and every pull request: the .NET job builds with warnings as errors, runs all unit and integration tests (Testcontainers on the Ubuntu runner) and fails on vulnerable NuGet packages; the web job runs on Node 22 with typecheck, Vitest and a production build.
* **macOS fixes for the local scripts:** `start-local.sh` no longer fails on an empty array under `set -u` with bash 3.2; `verify-isolation.sh` uses a function instead of an associative array; the demo tour generates ids with `uuidgen`; the PostgreSQL bootstrap script is executable.
* The web tests start Node with `--no-experimental-webstorage`, because Node 25 and later hide jsdom's `localStorage` and every test failed.
* **Dashboard UI clean-up:** layout, events and attempts views, settings page and landing page.
* **Dead code removed:** the unused `policy.sandbox_sessions` table (dropped by the `RemoveSandboxSessions` migration), unused API helpers, and a Gateway scope rule for `POST /v1/jobs/{id}:cancel`, which no service handles.
* **Docs clean-up:** the documentation now describes the finished system; planning documents were removed.
* Tests: 596 .NET (400 unit, 196 integration) and 79 web, all passing.

## 2026-10-24 · Gateway: a cancelled Redis command falls back instead of failing

* In the seconds around a Redis reconnect the driver can surface a command as `TaskCanceledException`. The Redis callers treated only `RedisException` and `TimeoutException` as transient, so `POST /v1/sandbox` answered 500 instead of using the in-process fallback.
* One shared rule (`RedisFailures.IsTransient`) now covers the rate limiter, the daily quota, the key revocation bus and the Redis health check.
* Tests: 7 new unit tests (driver exceptions, timeouts and cancellations are transient; programming errors are not).

## 2026-10-20 · Gateway, Failure Simulator and dashboard

* **Gateway** (`src/Gateway`, Policy module in `src/Services/PolicyService`): hashed API keys with scopes, rotation and revocation; ephemeral sandbox tenants limited to Simulator destinations; Redis token-bucket rate limits with an in-process fallback; daily quotas; audit log; YARP routing; OpenTelemetry, so a trace now starts at the edge. It serves the built dashboard, so http://localhost:5100 is both UI and API.
* **Identity tokens end to end:** the Webhook Service, Job Service and Simulator take the tenant for every `/v1` route from the Gateway's ES256 identity token (`RelayGrid.Security`). A present but invalid token is a 401 even with a development header. A service refuses to start without a public key unless DevAuth is on.
* **Failure Simulator** (`src/Services/FailureSimulator`): scenarios (always OK, always fail, fail first N, flaky, slow, timeout, status sequence), signature verification, and an expected-versus-actual report.
* **Dashboard** (`src/Web`): React and TypeScript; signs in with an API key held in `sessionStorage`; Overview, Events, Endpoints, Deliveries, Jobs, Observability, Simulator and Settings pages; a guided demo that runs a fail-twice-then-succeed delivery end to end; 429s are retried after `Retry-After`.
* **Containers:** the Simulator and Gateway (with the dashboard, built in a pinned Node stage) join the `app` Compose profile. Build cache mounts use `sharing=locked`.
* **`start-local.sh`** starts all four services, builds the dashboard (`--no-web` skips it) and reports migration failures.
* Tests: 589 .NET (393 unit, 196 integration) and 79 web.
* Config: `.env` needs `RG_IDENTITY_PRIVATE_KEY` and `RG_IDENTITY_PUBLIC_KEY` (`init-env.sh --add-missing` writes them). New setting `Gateway:WebRoot`. New migrations `InitialPolicySchema` (policy) and `InitialScenarios` (simulator).

## 2026-10-20 · Performance baseline, throughput fixes, local Grafana, containers

* **k6 baseline** (`tests/PerformanceTests`), recorded in [PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md). Four fixes followed:
  * **Batched publisher confirms.** The outbox relay sends a batch, then awaits all its confirms. Relay lag fell from 28 s to 63 ms (p50).
  * **Concurrent consumers.** 8 handlers each for job creation and attempt results; the result handler locks the delivery row (`FOR UPDATE`).
  * **Bounded connection pools.** Each service defaults to 30 connections unless the connection string sets a size.
  * **Histogram buckets per unit.** OpenTelemetry's defaults showed a 30 ms claim lag as 4.75 s.
* **Local Grafana:** `grafana/otel-lgtm:0.37.0` under the Compose profile `observability`, with a provisioned *RelayGrid delivery overview* dashboard and Grafana's analytics, update checks and plugin downloads switched off. `start-local.sh --observability` wires the services to it.
* **Container images:** one non-root Dockerfile for every .NET service, pinned SDK and runtime, and the `app` Compose profile.
* **Also added:** OpenTelemetry traces, metrics, logs and correlation ids; a sweep that re-requests deliveries stuck in `pending`; tested drain on shutdown; stats APIs for the dashboard; the event types API; a per-endpoint concurrency limit.
* Tests: 279 .NET, including new real-broker batch tests and an exactly-once burst test.
* Config: new optional settings `Worker:MaxConcurrentPerEndpoint` and `OTEL_METRIC_EXPORT_INTERVAL`. `IMessagePublisher` gained `PublishBatchAsync` with a default implementation.

## 2026-10-20 · The delivery pipeline works end to end

* New libraries `RelayGrid.Contracts`, `RelayGrid.Messaging` and `RelayGrid.Outbound`, and the **Job Service** (port 5102, schema `jobs`).
* **Outbox to RabbitMQ:** rows claimed with `SKIP LOCKED`, the relay woken after each commit and never polling when idle, rows marked only after the publisher confirm. Quorum queues with a delivery limit route repeat failures to a dead-letter queue. Consumers are idempotent through the inbox.
* **Job Service:** durable jobs with fencing tokens, lease recovery, full-jitter backoff honouring `Retry-After`, dead-lettering, cancellation, heartbeats, and an event-driven dispatcher that drains on shutdown.
* **Delivery:** requests signed per Standard Webhooks with secrets encrypted at rest and rotatable, sent through a connect-time SSRF guard with no redirects and capped reads. Every outcome is classified.
* **Webhook Service:** attempt history, replay as a new generation, and cancel.
* Fixed on the way: a tenant leak from a bare `IgnoreQueryFilters()`, `jsonb` outbox payloads changed to `json`, microsecond truncation of job times, and the heartbeat retry after a failed beat.
* Tests: 248, including six end-to-end pipeline scenarios over a real socket.
* Config: new keys `RG_SECRETS_KEY` and `RG_INTERNAL_TOKEN` (`init-env.sh --add-missing`). New migrations `AddInboxAndOutboxTracing` and `AddSigningSecretsAndAttempts` (webhooks) and `InitialJobs` (jobs).

## 2026-10-20 · Durable event acceptance and a local API explorer

* `POST /v1/events` writes the event, one delivery per matching enabled endpoint (exact type or `*`, de-duplicated) and one `delivery.requested` outbox message per delivery in one transaction, and answers 202 only after commit.
* `Idempotency-Key`: the same request replays the original response (`Idempotent-Replayed: true`); a different request gets 409; concurrent duplicates create exactly one event.
* Payloads are stored verbatim in a `json` column. `GET /v1/events` (cursor paging, type filter) and `GET /v1/events/{id}` (payload, deliveries, derived status).
* An unreachable database returns 503 with `Retry-After`. Events accept up to 256 KB; other routes 16 KB.
* Development-only API explorer at `/scalar`, with local assets and Scalar's telemetry and AI features disabled. A narrated tour script (`scripts/demo/webhook-service-tour.sh`).
* Tests: 174 (128 unit, 46 integration).

## 2026-10-20 · Logo assets

* The Layered Processing Chip logo, generated by resizing only: hero and docs widths in PNG and WebP, navbar heights, square icons, a multi-size `favicon.ico`, an `apple-touch-icon` and a 1280×640 social preview (`docs/assets/brand/`). See [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md#9-logo-layered-processing-chip).

## 2026-10-20 · Webhook Service: endpoints and subscriptions

* ASP.NET Core 10 minimal API with EF Core 10 and Npgsql (snake_case, schema `webhooks`, migrations history in the schema).
* Endpoint CRUD (soft delete, keyset paging with opaque cursors, PATCH semantics) and subscriptions (unique per endpoint and type, race-safe 409).
* A registration-time URL policy blocks non-https URLs, userinfo, localhost and private or reserved IP literals, including obfuscated forms.
* Problem Details for all errors; 16 KB body limit for both `Content-Length` and chunked bodies; `/health/live` and `/health/ready`; migrations through `-- migrate` as `rg_webhooks`.
* Tests: 120 (96 unit, 24 integration against a real PostgreSQL running the real `bootstrap.sql`).

## 2026-10-19 · Local infrastructure and design system

* Docker Compose with PostgreSQL 18.6, RabbitMQ 4.3.6 (management) and Redis 8.2.2, all bound to localhost with health checks, and an idempotent bootstrap that creates the four schemas and roles. PostgreSQL uses host port 55432 and SCRAM authentication on every TCP connection.
* `scripts/setup/init-env.sh` generates `.env`; `scripts/database/verify-isolation.sh` checks schema and role isolation (28/28).
* The Switchboard design system with measured contrast ([DESIGN_SYSTEM.md](DESIGN_SYSTEM.md)). SDK pinned to 10.0.402.

## 2026-10-19 · Architecture and decisions

* Architecture, data model, security model, service catalog and testing strategy, and ten architecture decision records ([adr/](adr/README.md)).
