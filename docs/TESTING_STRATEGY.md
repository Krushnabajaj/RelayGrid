# Testing strategy

How RelayGrid is tested, and how to run the tests. Current results are in [TEST_RESULTS.md](TEST_RESULTS.md); load-test results are in [PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md).

## Principles

1. **Behaviour over coverage numbers.** Tests are named after the behaviour they prove (`A_worker_that_lost_its_lease_cannot_overwrite_the_new_owner`), and every documented guarantee has at least one.
2. **Real infrastructure for infrastructure behaviour.** Anything about SQL locking, transactions, RabbitMQ confirms and acknowledgements, or Redis atomicity runs against real containers (Testcontainers). There is no mocking library; the few seams that need replacing (a publisher that fails on demand, a DNS resolver that returns private addresses, a stub receiver) are small hand-written fakes.
3. **Failure is a first-class test input.** Crashes, timeouts, duplicates, out-of-order messages and outages are induced deliberately.
4. **Deterministic time and randomness.** Domain code takes `TimeProvider` and an injectable `Random`, so backoff and lease expiry are tested with a manual clock instead of sleeping.

## Test projects

| Layer | Project | Tools | What it covers | Needs Docker |
|---|---|---|---|---|
| Unit | `tests/UnitTests` | xUnit v3 | Delivery state machine (every valid and invalid transition), derived event status, backoff and jitter bounds, outcome classification, Standard Webhooks test vectors, SSRF address ranges and URL policy, token-bucket maths, API key format, identity tokens, Simulator scenario behaviour, histogram buckets, and an architecture rule against disabling tenant filters | No |
| Integration | `tests/IntegrationTests` | xUnit v3, Testcontainers (PostgreSQL 18.6, RabbitMQ 4.3.6, Redis 8.2.2), `WebApplicationFactory` | Every API through real HTTP: idempotent event acceptance, cross-tenant 404s, body limits, schema ownership per role, outbox relay and inbox, concurrent `SKIP LOCKED` claims, fencing, lease recovery, Gateway authentication, scopes, rate limits across two Gateway instances, the Redis-down fallback, sandboxes, and audit | Yes |
| End to end | `tests/IntegrationTests/EndToEnd` | The real Webhook Service, Job Service and Simulator hosts, a real broker and a real socket | Retry then success with valid signatures; dead-letter then replay; non-retryable failure; timeout; DNS-rebinding block; cancel; drain on shutdown; one event is one trace; no secrets in logs; a burst delivered exactly once each | Yes |
| Frontend | `src/Web` (`*.test.ts(x)`) | Vitest, Testing Library, jsdom | Pages' loading, empty and error states; forms and validation; the guided demo; the API client (auth header, 401 and 429 handling); a rule that no file outside `tokens.css` uses a literal colour, font or radius | No |
| Performance | `tests/PerformanceTests` | k6 (`grafana/k6:1.3.0` container), SQL | Event acceptance latency and throughput, and where delivery time goes (`stage-lag.sql`) | Yes |

## Test data and isolation

* One PostgreSQL container per test run, initialised with the real `scripts/database/bootstrap.sql`, and migrations applied as each service's own role, exactly as locally.
* Tests isolate themselves with a fresh tenant id rather than resetting data. Tests that need a private world (their own outbox relay, job store or broker virtual host) create a private database or vhost.
* Every integration-test client calls with a signed identity token, as the Gateway would.

## Commands

Tests run on **Microsoft Testing Platform** (opted in through `global.json`). Docker must be running for the integration tests.

All .NET tests:

```bash
dotnet test
```

One project:

```bash
dotnet test --project tests/UnitTests
```

```bash
dotnet test --project tests/IntegrationTests
```

Dashboard tests and typecheck:

```bash
cd src/Web && npm ci && npm run typecheck && npm test
```

Load test (k6 runs in a pinned container with usage reporting switched off). Start the stack with `bash scripts/development/start-local.sh --observability` first:

```bash
docker run --rm -i -e K6_NO_USAGE_REPORT=true -e BASE=http://host.docker.internal:5101 -e RATE=100 -e DURATION=60s grafana/k6:1.3.0 run - < tests/PerformanceTests/ingest.js
```

Then find the slow stage with `tests/PerformanceTests/stage-lag.sql`.

## Continuous integration

GitHub Actions (`.github/workflows/ci.yml`) runs on every push to `main` and on every pull request:

| Job | Steps |
|---|---|
| Build and test (.NET) | Restore, build in Release with warnings as errors, all unit and integration tests (Ubuntu runners include Docker, so Testcontainers works), and a check that fails on any vulnerable NuGet package |
| Build and test (dashboard) | Node 22: `npm ci`, typecheck, Vitest, production build |

Load tests are run by hand; they are not part of CI.

## Not covered

* Browser-level tests (Playwright) and automated accessibility scans (axe-core).
* Message schema snapshot tests and OpenAPI diffing.
* Load through the Gateway, and long-running soak tests.
