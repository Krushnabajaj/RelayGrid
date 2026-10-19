# Requirements

> **As of 2026-10-19 every requirement is _Planned_.** Status moves to *In progress* / *Implemented* only when code exists, and the verification column is filled only after the named test passes. See [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md).

## Functional requirements

### HookRelay (webhook delivery)

| ID | Requirement | Milestone | Status |
|---|---|---|---|
| FR-W01 | Create, list, update, disable, delete endpoints (URL validated against destination policy) | M1 | Planned |
| FR-W02 | Register event types; subscribe endpoints to event types or `*` | M1 | Planned |
| FR-W03 | `POST /v1/events` persists event and deliveries in one transaction before returning `202` | M1 | Planned |
| FR-W04 | `Idempotency-Key`: same key+body → original response; same key, different body → `409` | M1 | Planned |
| FR-W05 | Deliver JSON via HTTPS POST with configurable timeout (default 10 s, max 30 s) | M1 | Planned |
| FR-W06 | Record each attempt: number, outcome, status, duration, error, trace id | M1 | Planned |
| FR-W07 | Retry eligible failures with exponential backoff + full jitter; honour `Retry-After` up to cap | M1 | Planned |
| FR-W08 | Configurable retry policy per endpoint (`standard`, `demo-fast`, bounded override) | M1 | Planned |
| FR-W09 | Dead-letter after retry exhaustion; non-retryable failures go to `Failed` | M1 | Planned |
| FR-W10 | Replay `Failed`/`DeadLettered` deliveries (single and bulk per event) | M3 | Planned |
| FR-W11 | Cancel `Pending`/`Retrying` deliveries | M3 | Planned |
| FR-W12 | Standard Webhooks HMAC signatures; secret rotation with overlap | M3 | Planned |
| FR-W13 | Explicit delivery state machine; invalid transitions rejected | M1 | Planned |
| FR-W14 | Delivery history with filters (state, endpoint, event type, time) and cursor pagination | M1 (API), M5 (UI) | Planned |
| FR-W15 | Signature verification guide with C# and Node examples | M3 | Planned |

### TaskForge (job processing)

| ID | Requirement | Milestone | Status |
|---|---|---|---|
| FR-J01 | Durable job records with state, attempts, `run_at` | M1 | Planned |
| FR-J02 | Concurrent-safe claiming (`SKIP LOCKED`) across multiple workers | M1 | Planned |
| FR-J03 | Leases with fencing tokens; recovery of expired leases | M3 | Planned |
| FR-J04 | Worker heartbeats and health listing | M3 | Planned |
| FR-J05 | Graceful shutdown: stop claiming, drain, release | M3 | Planned |
| FR-J06 | Job execution history | M1 | Planned |
| FR-J07 | Cancel eligible jobs | M3 | Planned |
| FR-J08 | Event-driven dispatch with adaptive timer; no constant polling when idle | M3 | Planned |
| FR-J09 | Poison messages dead-lettered in RabbitMQ | M3 | Planned |

### Gatekeeper (access and traffic)

| ID | Requirement | Milestone | Status |
|---|---|---|---|
| FR-G01 | API key create (shown once), list (prefix only), rotate, revoke | M2 | Planned |
| FR-G02 | Keys stored as SHA-256 hashes | M2 | Planned |
| FR-G03 | Tenant-scoped authorization; foreign ids → 404 | M2 | Planned |
| FR-G04 | Per-tenant token-bucket rate limit (Redis, coordinated across instances) | M2 | Planned |
| FR-G05 | `RateLimit-Policy`, `RateLimit`, `Retry-After` headers; `429` on exhaustion | M2 | Planned |
| FR-G06 | Daily event quota per tenant | M2 | Planned |
| FR-G07 | Audit log for key, policy, secret, replay, cancel operations | M2 | Planned |
| FR-G08 | Request size limits and input validation with Problem Details | M1 | Planned |
| FR-G09 | Sandbox tenants for public demo (pending ADR-0009 approval) | M2 | Planned |

### APIForge (simulator)

| ID | Requirement | Milestone | Status |
|---|---|---|---|
| FR-S01 | Scenarios: always OK, always fail (status), fail first N, flaky %, slow (≤ 30 s), timeout, status sequence | M1 (basic), M3 (all) | Planned |
| FR-S02 | Verify signatures; reject invalid/stale with 401 | M3 | Planned |
| FR-S03 | Show expected vs actual outcome per scenario | M5 | Planned |
| FR-S04 | Scenario and data expiry (24 h) | M3 | Planned |
| FR-S05 | Outbound SSRF protections for all delivery traffic | M3 | Planned |

### TracePilot (observability)

| ID | Requirement | Milestone | Status |
|---|---|---|---|
| FR-O01 | OTel traces across API, outbox, broker, job, attempt | M4 | Planned |
| FR-O02 | Metrics: attempts by outcome, latency histogram, due jobs, outbox pending, rate-limit rejections, worker activity | M4 | Planned |
| FR-O03 | Structured logs with correlation, trace and tenant ids; secrets redacted | M1 (basic), M4 | Planned |
| FR-O04 | Liveness/readiness endpoints per service | M1 | Planned |
| FR-O05 | Dashboard views linking failed event → attempts → trace | M5 | Planned |

## Non-functional requirements

| ID | Requirement | Target | How verified |
|---|---|---|---|
| NFR-01 | Event acceptance latency (local, p95) | < 50 ms at 100 req/s | k6 (to be measured, not assumed) |
| NFR-02 | No accepted event is lost if any single process crashes | Always | Reliability suite |
| NFR-03 | Tenant isolation | No cross-tenant read or write | Security matrix |
| NFR-04 | No secrets in logs or repository | Always | Log-capture test, gitleaks |
| NFR-05 | Accessibility | WCAG 2.2 AA contrast; keyboard-operable | axe + manual check |
| NFR-06 | Infrastructure cost | ₹0 unless owner approves otherwise | DEPLOYMENT_AND_COSTS.md |
| NFR-07 | Clean-checkout setup | Documented commands work on a fresh machine | Manual run recorded in TEST_RESULTS |

## Explicitly excluded

Exactly-once delivery guarantees; ordered delivery (MVP); payload transformation; arbitrary outbound destinations in the public demo; pricing/billing; Kafka, MongoDB, Elasticsearch, Kubernetes.
