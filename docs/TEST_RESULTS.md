# Test results

Actual results only. How the tests are organised is described in [TESTING_STRATEGY.md](TESTING_STRATEGY.md).

## Current results (2026-12-08)

**Environment:** macOS (arm64), .NET SDK 10.0.404, Docker 29.9, Node 22 and Node 26. GitHub Actions runs the same suites on Ubuntu on every push to `main` and every pull request.

| Suite | Command | Result |
|---|---|---|
| .NET, all tests | `dotnet test` | **596/596 pass** (400 unit, 196 integration), 0 build warnings |
| Dashboard | `npm test` in `src/Web` | **79/79 pass** (9 files) |
| Dashboard typecheck and build | `npm run typecheck`, `npm run build` | Pass |
| Vulnerable packages | `dotnet list RelayGrid.slnx package --vulnerable --include-transitive` | None found |
| Schema and role isolation | `bash scripts/database/verify-isolation.sh` | 28/28 pass: own-schema writes allowed; cross-schema reads, creating in `public`, creating schemas and wrong passwords all refused |

## What the main suites prove

| Area | Tests | Result |
|---|---|---|
| Event acceptance | `EventsApiTests`, `DatabaseOutageTests` | Fan-out to exact and `*` subscriptions (once each), not to disabled or other-type endpoints; one outbox message per delivery; payload stored byte-for-byte; same idempotency key replays the response, a different body gets 409, 8 concurrent same-key requests create 1 event; the same key in two tenants creates two events; 256 KB versus 16 KB body limits; cross-tenant 404; an unreachable database gives 503 with `Retry-After: 5` |
| Outbox relay | `OutboxRelayTests`, `EventPublishingTests`, `RabbitMqPublisherTests` | Ordered batches; a failed publish keeps the row and retries; a lost confirm causes a duplicate, never a loss; two concurrent relays publish 200 rows exactly once each; an idle relay issues **zero** queries until signalled; events are accepted with RabbitMQ down (readiness `Degraded`); one unroutable message in a batch fails alone |
| Job store | `JobStoreTests` | Idempotent job creation; **6 workers × 300 jobs, each claimed exactly once**; no claim before `run_at`; the per-endpoint limit holds; a **zombie worker cannot overwrite the new owner** (fencing) and recovery requeues its job; backoff then dead-letter; cancellation of queued and running jobs |
| Attempt results | `AttemptResultsTests`, `DeliveriesApiTests` | 10 deliveries × 3 results published newest-first all end `succeeded` with 3 attempts; duplicate, late and superseded results never move state backwards; replay starts generation 1; cancel publishes a cancel request |
| End to end | `DeliveryPipelineTests` | 503, 500, 200 delivered with valid Standard Webhooks signatures and a stable `webhook-id`; 5 × 500 then dead-lettered, replayed and delivered; 410 fails after one attempt; a 4 s receiver with a 1 s timeout times out, then succeeds; a hostname resolving to `10.0.0.5` is blocked at connect time; cancel stops further attempts; shutdown drains or releases in-flight attempts; one event is one trace; no secrets in logs; 60 events each delivered exactly once; the real Simulator verifies every signed retry (3 received, 0 rejected) |
| Gateway | `GatewayAuthTests`, `RateLimitTests`, `ProxyTests`, `SandboxTests` | 401 and 403 rules and the scope matrix; key rotation and revocation, including across two instances; plaintext keys never in the database or logs; 429 with `RateLimit` headers; one global limit across two instances; Redis-down fallback; daily quota; sandboxes limited to Simulator destinations and purged on expiry; audit entries without secrets |
| Identity tokens | `TenantIdentityTests`, `InternalIdentityTokenTests` | A valid token scopes to its tenant; another service's audience, an expired token and a forged token get 401, the forged one even with a valid development header; without DevAuth the development header is refused |
| Simulator | `HookModesTests`, `HookSignatureTests`, `ScenariosApiTests`, `ReceivedRequestsTests` | Every scenario mode; tampered, unsigned, stale and wrong-key requests get 401 and don't count as failures; signing secrets are never returned |

## Manual checks on the running stack

Run against both the host workflow (`start-local.sh --observability`) and the containers (`app` and `observability` profiles):

| Check | Result |
|---|---|
| Health | All four services `Healthy`; every migrate container exits 0; containers run as `uid=1654(app)` |
| API through the Gateway | Every dashboard API answers 200 with a sandbox key and 401 without one; `/internal` routes are 404 |
| Guided demo | 503, 503, 200, recovered about 3 s after sending; the Simulator reports 3 received and 0 rejected signatures |
| Wrong signing secret | The Simulator answers 401, the attempt is non-retryable, and the delivery is `failed` after one attempt |
| Always-failing receiver | 5 × 500 with growing gaps, then `dead_lettered`; after fixing the receiver, a replay (generation 1) succeeds |
| Idempotency | 202, then 202 with `Idempotent-Replayed`, then 409 for a different body |
| Tracing | One `POST /v1/events` trace in Tempo spans gateway, webhook-service, job-service and simulator; a failed attempt's trace id in the dashboard opens it |
| Layout | Every page loads without errors and without horizontal overflow at 375 px |

## Defects found by testing

Each was fixed and is now covered by a test unless noted.

1. **Tenant leak in `GET /v1/deliveries`.** A bare `IgnoreQueryFilters()`, used to include soft-deleted endpoints, disabled the tenant filter for the whole query. Fixed with EF Core 10 named filters; an architecture test now forbids the pattern.
2. The outbox stored `jsonb`, so PostgreSQL re-formatted messages. Changed to `json` so messages are published byte-for-byte.
3. Job times weren't truncated to PostgreSQL's microsecond precision, so comparisons drifted.
4. The worker heartbeat waited a full interval after a failed beat; it now retries after 2 s.
5. Malformed JSON returned 500 in Development. A dedicated exception handler now returns 400 in every environment.
6. An oversized chunked body was read in full under the test server and failed validation (400) instead of 413. Bodies are now wrapped in a limiting stream, so enforcement does not depend on the host.
7. A wrong PostgreSQL password was accepted over loopback TCP inside the container (the image trusts it by default). Compose now sets `--auth-host=scram-sha-256`, and `verify-isolation.sh` checks wrong passwords.
8. `SchemaOwnershipTests` depended on test order: another suite had already migrated the `policy` schema into the shared database. It now checks the `webhooks` schema exactly and every schema's owner.
9. On reruns, the guided demo watched another endpoint's delivery. It now picks its own endpoint's delivery and removes earlier demo endpoints first.
10. Parallel image builds sharing one NuGet cache mount corrupted each other's restores. Fixed with `sharing=locked`.
11. A Redis command cancelled during a reconnect surfaced as a 500 from `POST /v1/sandbox` instead of using the in-process fallback. One shared rule (`RedisFailures.IsTransient`) now covers every Redis caller. The reconnect race itself has no automated reproduction; the classification is unit-tested.
12. On Node 25 and later, Node's own `localStorage` hid jsdom's and failed every web test. The test setup now turns it off.
13. Load testing found four throughput limits (serial publisher confirms, serial consumers, unbounded connection pools, unsuitable histogram buckets). See [PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md).

## Test count over time

| Date | Change | .NET tests | Web tests |
|---|---|---|---|
| 2026-10-19 | Local infrastructure and isolation checks | n/a (28/28 isolation checks) | n/a |
| 2026-10-20 | Endpoints and subscriptions | 120 | n/a |
| 2026-10-20 | Durable event acceptance | 174 | n/a |
| 2026-10-20 | Messaging, Job Service, end-to-end pipeline | 248 | n/a |
| 2026-10-20 | Throughput fixes, observability, containers | 279 | n/a |
| 2026-10-20 | Gateway, Simulator and dashboard | 589 | 79 |
| 2026-10-24 | Redis reconnect fix | 596 | 79 |
| 2026-12-08 | Release prep (CI on GitHub Actions) | 596 | 79 |

## Not covered

* Browser-level end-to-end tests and automated accessibility scans.
* Load through the Gateway, Release-build performance, and many endpoints or slow receivers under load.
* The sandbox rate limit (2 requests a second) under the dashboard's polling over long sessions. 429s are retried, but this was not measured.
