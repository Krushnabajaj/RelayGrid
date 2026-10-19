# Testing Strategy

> **Status: PROPOSED (2026-10-19). No tests exist yet.** Results will be recorded in [TEST_RESULTS.md](TEST_RESULTS.md) (created when the first tests run). Coverage percentages are measured, never estimated.

## Principles

1. **Behaviour over coverage numbers.** Every acceptance criterion in [REQUIREMENTS.md](REQUIREMENTS.md) maps to at least one named test.
2. **Real infrastructure for infrastructure behaviour.** Anything about SQL locking, transactions, RabbitMQ acks or Redis atomicity is tested against real containers (Testcontainers). Mocks are for pure units only.
3. **Failure is a first-class test input.** Crashes, timeouts, duplicates and outages are induced deliberately.
4. **Deterministic time and randomness.** Domain code takes `TimeProvider` and an injectable random source so backoff and lease expiry are testable without sleeping.

## Test pyramid

| Layer | Project (planned) | Tools | Examples | Needs Docker |
|---|---|---|---|---|
| Unit | `tests/UnitTests` | xUnit, NSubstitute (only where a seam is needed) | Delivery/job state machines (every valid and invalid transition), backoff + jitter bounds, outcome classification table, Standard Webhooks test vectors, SSRF IP classifier, token-bucket math, API key format/verify | No |
| Integration | `tests/IntegrationTests` | xUnit, Testcontainers (PostgreSQL 18, RabbitMQ 4.x, Redis), `WebApplicationFactory` | Idempotent event acceptance; outbox → broker → inbox; `SKIP LOCKED` with concurrent workers; lease expiry + fencing; schema role isolation; Redis Lua bucket with two Gateway instances | Yes |
| Contract | `tests/ContractTests` | xUnit + JSON schema snapshots (Verify) | Message schema compatibility for `delivery.*`; OpenAPI snapshot diff for public API | No |
| Security | `tests/SecurityTests` | xUnit, WebApplicationFactory | Cross-tenant matrix (every route × foreign id → 404); missing/invalid/revoked key → 401; SSRF matrix incl. DNS rebinding via custom resolver; signature rejection; log capture contains no secrets; body size limits | Mostly |
| Reliability | `tests/IntegrationTests/Reliability` | Testcontainers + process control | Kill worker mid-attempt → recovered; pause RabbitMQ container → events still accepted, outbox drains; PostgreSQL down → 503 then recovery; poison message → DLQ; duplicate message injection; graceful shutdown drains | Yes |
| End-to-end | `tests/EndToEndTests` | Docker Compose + xUnit HTTP client; Playwright for UI later | Register endpoint → send event → simulator fails 3× → succeeds; dead-letter → replay → success; rate limit 429 | Yes |
| Performance | `tests/PerformanceTests` | k6 | Event ingestion throughput and latency; delivery throughput with N workers; rate-limit accuracy | Yes |
| Frontend | `src/Web/tests` | Vitest, Testing Library, Playwright, axe-core | Components' loading/empty/error states; keyboard navigation; accessibility scans | No / Yes for Playwright |

## Test data

* Each integration test class gets a fresh schema set (or database) in a shared container to keep tests isolated and fast.
* Builders (`EventBuilder`, `EndpointBuilder`) instead of shared fixtures with hidden state.
* Demo seed data lives in `scripts/demo/` and is flagged `is_sample`.

## Commands (verified 2026-10-20)

Tests run on **Microsoft Testing Platform** (opted in via `global.json`), which xunit.v3 4.x requires on the .NET 10 SDK. Docker must be running for integration tests.

```bash
dotnet test
```

```bash
dotnet test --project tests/UnitTests
```

```bash
dotnet test --project tests/IntegrationTests
```

Performance (k6 runs in a pinned container, so nothing needs installing; usage reporting is switched off). Start the stack with `bash scripts/development/start-local.sh --observability` first:

```bash
docker run --rm -i -e K6_NO_USAGE_REPORT=true -e BASE=http://host.docker.internal:5101 -e RATE=100 -e DURATION=60s grafana/k6:1.3.0 run - < tests/PerformanceTests/ingest.js
```

Then find the slow stage with `tests/PerformanceTests/stage-lag.sql`. Results: PERFORMANCE_RESULTS.md.

## CI (GitHub Actions, planned)

| Job | Trigger | Runs |
|---|---|---|
| `build-test` | push, PR | restore, build (warnings as errors), unit, contract, integration and security tests (ubuntu runners include Docker, so Testcontainers works) |
| `web` | push, PR | `npm ci`, typecheck, lint, Vitest, build |
| `e2e` | PR to main, nightly | Compose up, E2E suite, Playwright smoke |
| `security` | push, weekly | `dotnet list package --vulnerable`, `npm audit`, gitleaks, CodeQL |
| `perf` | manual | k6 against Compose; results attached as artifact, summarised in PERFORMANCE_RESULTS.md |

## Local prerequisites

* Docker Desktop **running** (it was installed but not running on 2026-10-19).
* .NET SDK 10.0.4xx (installed: 10.0.402).
* Node.js 24 LTS (installed: 20.16, which is end-of-life and below Vite 8's minimum of 20.19).
* k6: not needed locally; the pinned `grafana/k6:1.3.0` image is used.
