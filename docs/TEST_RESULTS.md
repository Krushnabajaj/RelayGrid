# Test Results

Actual results only. Each run records date, environment, command and outcome, including failures.

## 2026-10-24 · Owner walkthrough and the Redis-reconnect fix

**What was run:** the owner followed a 12-step walkthrough in their own browser against the container stack: guided demo (503, 503, 200; report 3 received, 0 rejected signatures), a scenario with a mismatched signing secret (401 → *non-retryable* → `failed` after one attempt, as designed; the Simulator reported 1 rejected signature), an always-failing receiver (5 × 500 at :31, :32, :33, :37, :43 → `dead_lettered`), a fix-and-replay (replay generation 1, succeeded), the idempotency sequence (202 → 202 replayed → 409), and one trace in Tempo (59 spans, 4 services, 190 ms).

**Defect found and fixed:** the first *Run the demo* click, about a second after Docker restarted, got a 500 from `POST /v1/sandbox`: a Redis command cancelled during reconnect was not treated as a transient failure. See CHANGELOG 2026-10-24. After the fix: Gateway unit 112/112, integration 57/57.

**Not covered:** the reconnect race itself has no automated reproduction; the fix is covered by the classification test.

## 2026-10-20 · Merged Gateway, Simulator and dashboard, end to end

**Environment:** as below, plus Node 20.16 for the dashboard (`npm ci` from the lockfile, audit and fund calls off) and `node:20.18.0-alpine` inside the Gateway image.

| Suite | Command | Result |
|---|---|---|
| .NET, everything | `dotnet test` | **596/596 pass** (400 unit, 196 integration), 0 build warnings (2026-12-08, macOS arm64, .NET SDK 10.0.404) |
| Web | `npx vitest run` in `src/Web` | **79/79 pass** (9 files) |
| Identity tokens | `TenantIdentityTests` | A valid token scopes to its tenant. Another service's audience, an expired token and a forged token get 401; the forged one does even with a valid dev header. Without DevAuth the dev header is refused, but tokens work |
| Real Simulator end to end | `The_failure_simulator_verifies_each_signed_retry…` | The Simulator runs on a real loopback socket and verifies with the endpoint's secret. Answers 503, 503, 200; its report: 3 received, 0 rejected signatures, matches expectation |
| Live stack, host (`start-local.sh --observability`) | browser + fetch | All four services `Healthy`. Every dashboard API answers 200 through the Gateway with a sandbox key, 401 without a key, and `/internal` 404. Every page loads with no error and no horizontal overflow at 375 px |
| Guided demo, host | browser | 3 attempts (503, 503, 200), recovered about 3 s after sending. Simulator report: 3 received, 0 rejected, matches expectation |
| Live stack, containers (`app` + `observability` profiles) | browser | All migrate containers exit 0. A fresh sandbox's demo delivered to `http://simulator:8080` and recovered the same way |
| Tracing | Tempo | One `POST /v1/events` trace with 33 spans across gateway, webhook-service, job-service and simulator. A 503 attempt's trace id from the dashboard opens it |

**Defects found and fixed:**
1. `SchemaOwnershipTests` failed in one full run: the Gateway tests had migrated the `policy` schema into the shared test database first. The test now checks the `webhooks` schema exactly and every schema's owner.
2. On reruns, the demo's report showed 2 of 3 requests, because the demo watched the wrong delivery. In the same sandbox, earlier demo endpoints also received the event, and `deliveries[0]` was one of theirs. The demo now picks its own endpoint's delivery and removes earlier demo endpoints first. Found by checking the database; a test now covers both points.
3. Parallel image builds sharing one NuGet cache mount corrupted each other's restores. Fixed with `sharing=locked`.
4. Two test API keys in the new web tests had 13 characters where the format has 12.

**Not covered:**
* a clean-checkout setup on another machine;
* CI on GitHub (nothing is pushed);
* load tests through the Gateway;
* the sandbox rate limit (2/s) under the dashboard's polling over long sessions. 429s are retried, but this was not measured.

## 2026-10-20 · Performance baseline, throughput fixes, Grafana, containers

**Environment:** as below, plus `grafana/k6:1.3.0`, `grafana/otel-lgtm:0.37.0`, and images built from `infrastructure/docker/service.Dockerfile`.

| Suite | Command | Result |
|---|---|---|
| Everything | `dotnet test` | **279/279 pass** (190 unit, 89 integration), about 1 m 5 s |
| New: real-broker batch publishing | `RabbitMqPublisherTests` (2) | 120 messages in batches of 50, all confirmed and received in order; one unroutable message in a batch fails alone, the others are confirmed, and the next publish works |
| New: burst end to end | `A_burst_of_events_is_delivered_exactly_once_each` | 60 events delivered, each `webhook-id` exactly once |
| New: concurrent out-of-order results | `AttemptResultsTests` | 10 deliveries × 3 results published newest-first: all end `succeeded` with 3 attempts |
| New: unit | `DatabaseConnectionTests` (5), `Histograms_resolve_the_small_values…` | Pool bounded to 30 unless set; explicit sizes kept; password from env; bucket boundaries fit the units |
| Flakiness check | the four suites above, 3 repeats | 16/16 each time |
| Load | k6, 8 runs | PERFORMANCE_RESULTS.md: 100 events/s accepted with no errors in every run but one, which had 3 failures (`53300`, fixed); the defaults keep pace at 50/s |
| Containers | `docker compose … --profile app --profile observability up --build --wait` | Migrations exit 0, both services `Healthy`, run as `app` (uid 1654); event delivered (200, 13 ms); one 26-span trace in Tempo |
| Local Grafana | manual | Dashboard provisioned and showing live rates; no app plugins installed; analytics, update and news settings confirmed in the Grafana process |

**Defects found by load testing and fixed** (details in PERFORMANCE_RESULTS.md):
1. The outbox relay awaited one broker confirm per message, capping it at about 59 messages/s.
2. Consumers handled one message at a time, capping intake at about 65 messages/s.
3. Connection pools could exhaust PostgreSQL's `max_connections`: 3 requests failed with `53300`.
4. Default histogram buckets made the dashboard's latency percentiles meaningless below 5 units.
5. The k6 script gave each virtual user its own tenant.

**Own mistake, recorded:** a failed scripted edit left the old demo tour in place, and it was run once against the containers. Its endpoints pointed at `billing.example.com` and `audit.example.com`. The Job Service then made 6 delivery attempts; each failed at DNS lookup ("Name or service not known"). So DNS queries for those two reserved names left the machine, but no connection was made and no payload was sent. One delivery dead-lettered and the other was cancelled at once. The tour, the `.http` file and DEPLOYMENT.md now use a local receiver, and the tour refuses non-localhost receivers.

**Not covered:** the parallel branches (not merged); Release-build performance; many endpoints or slow receivers under load.

## 2026-10-20 · RG-012 to RG-018: messaging, Job Service, end-to-end pipeline

**Environment:** Windows 11, .NET SDK 10.0.402, Docker Desktop 29.8.2, Testcontainers 4.16.0 (`postgres:18.6-alpine`, `rabbitmq:4.3.6-management-alpine`), Microsoft Testing Platform.

| Suite | Command | Result |
|---|---|---|
| Everything | `dotnet test` | **248/248 pass** (172 unit, 76 integration), 1 m 23 s |
| Outbox relay (private database per test, injected publisher faults) | `OutboxRelayTests` | Ordered batches; failed publish keeps the row and retries; a lost confirm causes a duplicate, never a loss; two concurrent relays publish 200 rows exactly once each; idle relay issues **zero** queries until signalled |
| Real broker | `EventPublishingTests` | `delivery.requested` arrives with message id, type, persistent mode; row marked published only after the confirm; events accepted with RabbitMQ unreachable (readiness `Degraded`, 200) |
| Webhook Service additions | `DeliveriesApiTests` | Internal dispatch needs the token; secret rotation signs with both; attempt results move state; duplicate, late and superseded results never move state backwards; cancel publishes a cancel request; replay starts generation 1; list filters; **cross-tenant isolation** |
| Job store (private database, manual clock) | `JobStoreTests` (12) | Idempotent creation; **6 workers × 300 jobs, each claimed exactly once**; not claimed before `run_at`; **zombie worker can't overwrite the new owner** (fencing); backoff → dead-letter after 5; final outcomes; deferred attempts don't count; cancel queued and running; next-wake calculation |
| End to end (both services, private DB + vhost, real socket, fake DNS) | `DeliveryPipelineTests` (6) | 503 → 500 → 200 delivered with valid Standard Webhooks signatures and stable `webhook-id`; 5 × 500 → dead-lettered → replay → delivered; 410 → failed after one attempt; 4 s receiver with 1 s timeout → timeout then success; hostname resolving to 10.0.0.5 → blocked at connect time; cancel stops further attempts |
| Unit | `StandardWebhooksTests`, `SsrfGuardTests`, `RetryAndClassificationTests`, `TenantIsolationRulesTests` | Published Standard Webhooks vector matches; rebinding and private answers refused; jitter bounds; status classification table; no bare `IgnoreQueryFilters()` in public API code |
| Live stack | `bash scripts/development/start-local.sh` + curl | Both services healthy; event → signed delivery → `succeeded` in ~150 ms; worker heartbeat healthy |

**Defects found by these tests and fixed:**
1. **Tenant leak in `GET /v1/deliveries`.** A bare `IgnoreQueryFilters()` (used to include soft-deleted endpoints) disabled the tenant filter for the whole query. Fixed with EF Core 10 named filters, and an architecture test now forbids the pattern.
2. The outbox stored `jsonb`, so PostgreSQL re-formatted messages. Changed to `json` so messages are published byte-for-byte.
3. Job times weren't truncated to PostgreSQL's microsecond precision. Fixed.
4. The worker heartbeat waited a full interval after a failed beat; it now retries after 2 s.

**Observed but not a defect:** `dotnet ef migrations remove` tried to connect to `localhost:5432`, the owner's own PostgreSQL. It failed to authenticate and changed nothing. Design-time factories now point at the Compose database on 55432.

**Not covered:** graceful-shutdown drain (implemented, no automated test yet); the Simulator and Gateway (parallel sessions); CI on GitHub (no remote, by the owner's choice).

## 2026-10-20 · RG-011 Event acceptance

**Environment:** as for RG-010 below.

| Suite | Command | Result |
|---|---|---|
| All tests | `dotnet test` | **174/174 pass** (128 unit, 46 integration) |
| New unit tests | `DeliveryLifecycleTests` | All 12 allowed transitions accepted; the other 24 of the 36 state pairs rejected; replay resets attempts and bumps generation; derived event status for 9 delivery mixes; idempotency key rules; request hash ignores whitespace but not values, key order or type; payload kept verbatim |
| New integration tests | `EventsApiTests`, `DatabaseOutageTests` | Fan-out to exact + `*` + both (once) and not to disabled or other-type endpoints; one outbox message per delivery; no-subscriber events; verbatim payload; replay with `Idempotent-Replayed`; 409 on key reuse; 8 concurrent same-key requests → 1 event, 1 outbox row; same key in two tenants → two events; 7 validation cases; 256 KB vs 16 KB limits; paging + type filter; cross-tenant 404; unreachable DB → 503 + `Retry-After: 5`, ready 503, live 200 |
| Manual: API explorer | open `/scalar`, send `POST /v1/endpoints` | 201 Created. Browser resource hosts: only `localhost:5101`. Telemetry, AI and MCP UI absent |
| Manual: demo tour | `bash scripts/demo/webhook-service-tour.sh` | All 7 steps behave as narrated (201, 202, replayed 202, 409, 200 with 2 pending deliveries, 400 metadata URL, 404 other tenant) |

**Failures found and fixed:** a compile error from xunit v3 `TheoryDataRow` indexing; `SchemaOwnershipTests` still expected the RG-010 table list; the tour script printed headers and bodies twice (awk case-insensitive match).

## 2026-10-20 · RG-010 Webhook Service endpoints and subscriptions

**Environment:** Windows 11, .NET SDK 10.0.402, Docker Desktop 29.8.2, Microsoft Testing Platform (xunit.v3 4.0.2), Testcontainers 4.16.0 with `postgres:18.6-alpine`.

| Suite | Command | Result |
|---|---|---|
| Build, Debug and Release (warnings are errors) | `dotnet build RelayGrid.slnx -c Release` | Pass, 0 warnings |
| Unit tests | `dotnet test --project tests/UnitTests` | **96/96 pass**: URL policy (incl. decimal/hex/IPv4-mapped IP forms), blocked ranges and their boundaries, prefixed ids, event type names, cursors, endpoint domain rules |
| Integration tests (real PostgreSQL, real `bootstrap.sql`, migrations as `rg_webhooks`) | `dotnet test --project tests/IntegrationTests` | **24/24 pass**: CRUD, defaults, validation Problem Details, malformed JSON → 400, Content-Length and chunked bodies over 16 KB → 413, missing tenant → 401, cross-tenant 404 on every operation, keyset paging without gaps or duplicates, PATCH semantics, soft delete, subscription conflicts incl. 8 concurrent identical requests → exactly one, health endpoints, schema ownership, other roles denied (42501) |
| Whole solution, Release | `dotnet test --solution RelayGrid.slnx -c Release` | 120/120 pass |
| Vulnerable packages | `dotnet list RelayGrid.slnx package --vulnerable --include-transitive` | None found |
| Manual smoke on Kestrel against Compose Postgres | `dotnet run -- migrate`, then `dotnet run` + curl | Migration applied as `rg_webhooks`; ready = Healthy; create → 201; metadata IP → 400; 20 KB chunked → 413; OpenAPI lists 4 paths |

### Failures found and fixed

1. **Malformed JSON returned 500** in Development, because minimal APIs throw `BadHttpRequestException` there and the generic handler converted it. Fixed with `BadRequestExceptionHandler`, which applies in every environment.
2. **An oversized chunked body was read in full under TestServer**, because the host ignored the max-request-body-size feature. The request then failed on validation (400) instead of 413. Fixed by wrapping the body in a limiting stream, so enforcement no longer depends on the host.
3. The build failed until `global.json` opted into Microsoft Testing Platform. xunit.v3 4.x no longer supports VSTest on the .NET 10 SDK.

### Not covered

* CI on GitHub has not run yet (no remote).
* Tests ran on Windows only. Linux is expected via CI.

## 2026-10-19 · M0 infrastructure verification

**Environment:** Windows 11 Home 10.0.26200, Docker Desktop 29.8.2 (WSL2 Linux engine), Git Bash; images `postgres:18.6-alpine`, `rabbitmq:4.3.6-management-alpine`, `redis:8.2.2-alpine`.

| Check | Command | Result |
|---|---|---|
| Compose file is valid | `docker compose config --quiet` | Pass |
| Pinned image tags exist | `docker compose pull` | Pass (all three pulled) |
| All services healthy | `docker compose up -d` then `docker compose ps` | Pass after one fix (see below): postgres, rabbitmq and redis `(healthy)` |
| Schema/role isolation (ADR-0003) | `bash scripts/database/verify-isolation.sh` | **Pass, 28/28**: own-schema write (4), cross-schema read denied (12), create in `public` denied (4), create schema denied (4), wrong password rejected (4) |
| Bootstrap is idempotent | re-run `01-bootstrap.sh` against the initialised database | Pass (exit 0; "already exists, skipping" notices; isolation still 24/24 at that point) |
| Redis requires auth | `redis-cli ping` without password | Pass (`NOAUTH Authentication required`) |
| RabbitMQ credentials | `rabbitmqctl authenticate_user` | Pass (`Success`) |
| SDK pin | `dotnet --version` in repo root | Pass (`10.0.402`) |

### Failures found and fixed during the run

1. **Port 5432 already in use** by a locally installed PostgreSQL. Changed the default host port to 55432.
2. **Wrong password accepted** for loopback TCP inside the container (the image's `initdb` default is `trust` for 127.0.0.1). Added `POSTGRES_INITDB_ARGS=--auth-host=scram-sha-256`, recreated the stack's volumes, and added wrong-password checks to the script. Re-run: 28/28.

### Not covered yet

* No application code, unit tests or integration tests exist.
* The isolation check is a shell smoke test; M1 adds a Testcontainers integration test for the same rules.
* No check from a non-Windows machine or a clean clone yet.
