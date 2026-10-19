# RelayGrid Architecture

> **Status: PROPOSED (2026-10-19).** Nothing in this document is implemented yet. It is the design we intend to build and test, written so that it can be reviewed before code exists. Sections will be marked *Implemented* / *Tested* only after verification (see [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md)).

## 1. What the system does, in one paragraph

A developer registers an **endpoint** (a URL they own) and **subscribes** it to event types. Their application sends RelayGrid an **event**. RelayGrid stores the event durably, then answers `202 Accepted`. For every matching subscription it creates a **delivery**, and a background worker POSTs the signed event to the endpoint. Every try is an **attempt**. Failed attempts are retried with exponential backoff and jitter; when retries run out the delivery is **dead-lettered** and can be **replayed**. The dashboard shows every step, and OpenTelemetry traces connect the original API call to each attempt.

**Accepted is not delivered.** `202 Accepted` means "your event is stored and will be delivered at least once if the endpoint ever succeeds within the retry policy". It does not mean the receiver got it. Delivery success is visible only on the delivery record.

## 2. Vocabulary: module, service, deployable, microservice

The brief asks for these to be kept distinct, so the rest of this document uses them precisely.

| Term | Meaning here | RelayGrid example |
|---|---|---|
| **Logical module** | Code with a clear responsibility and an interface, compiled into some host. No separate process. | The *Policy* module (API keys, tenant policies), a class library hosted inside the Gateway process. |
| **Independently executable service** | Its own process with its own entry point; can be started and stopped alone. | `job-service` worker. |
| **Separately deployed service** | An executable service that has its own deployment unit (container, release cadence, scaling settings). | `webhook-service` as its own Cloud Run service. |
| **Microservice** | A separately deployed service that also *exclusively owns its data* and has its own operational responsibility (health, alerts, on-call story). | `webhook-service` owns schema `webhooks`; no other service can read those tables. |

A module can graduate to a microservice later without rewriting its domain code, because module boundaries are already enforced by separate projects, separate DbContexts and separate database schemas.

## 3. System context

```mermaid
flowchart LR
  dev["Developer / client app"] -- "REST + API key" --> gw
  ui["Dashboard (React, static)"] -- "REST + session" --> gw

  subgraph RelayGrid
    gw["Gateway<br/>(YARP + Gatekeeper/Policy module)"]
    wh["Webhook Service<br/>(HookRelay)"]
    js["Job Service<br/>(TaskForge worker)"]
    sim["Failure Simulator<br/>(APIForge)"]
    pg[("PostgreSQL<br/>schema per service")]
    mq{{"RabbitMQ<br/>integration events"}}
    rd[("Redis<br/>rate-limit buckets, caches")]
    otel["OTel Collector → traces/metrics/logs<br/>(TracePilot)"]
  end

  gw -- "HTTP (internal identity token)" --> wh
  gw --> rd
  gw --> pg
  wh --> pg
  wh -- "outbox relay" --> mq
  mq -- "delivery.requested" --> js
  js --> pg
  js -- "attempt-completed (outbox)" --> mq
  mq --> wh
  js -- "GET dispatch spec (internal)" --> wh
  js -- "signed POST" --> sim
  js -- "signed POST (SSRF-guarded)" --> ext["Customer endpoint<br/>(public HTTPS)"]
  gw & wh & js & sim -. OTLP .-> otel
```

**How to read it:** solid arrows are runtime calls. Only the Gateway is publicly reachable (the Simulator is reachable only by the worker, plus a read-only results API through the Gateway). PostgreSQL is one server, but each service connects with its own database role that can only see its own schema.

## 4. Service boundaries and deployables

| Logical capability | Brief module | Hosted in (MVP) | Deployable? | Owns data | Why this boundary |
|---|---|---|---|---|---|
| Edge: routing, authN, rate limits, correlation | Gatekeeper | `gateway` | Yes | — | Single public entry point; hot path; scales with request volume. |
| API keys, tenant policy, quotas, audit log | Gatekeeper | `gateway` (Policy module, separate library) | **No, module** | `policy` | Every request needs key validation; in-process lookup avoids a network hop per request. Extraction trigger: admin features need an independent release cadence, or a second consumer of policy data appears. |
| Endpoints, subscriptions, events, deliveries, attempts | HookRelay | `webhook-service` | Yes | `webhooks` | Core domain. Request-driven API plus an outbox relay. |
| Durable jobs, leases, retries, worker health | TaskForge | `job-service` | Yes | `jobs` | Long-running outbound I/O with a completely different scaling and failure profile from the API. |
| Controlled test receiver, failure scenarios | APIForge | `simulator` | Yes | `simulator` | Security isolation: it receives traffic and must never share a process with code holding tenant secrets. Request-driven, can scale to zero. |
| Telemetry setup, conventions, dashboard views | TracePilot | Shared library + Grafana + dashboard pages | **No, library** | — | No business data of its own. A separate service would be operational cost with no responsibility. |
| Developer dashboard and landing page | — | `web` (static) | Yes (static files) | — | Pure client of documented APIs. |

So the MVP has **4 backend deployables + 1 static frontend + 3 infrastructure dependencies**, not seven services. See [ADR-0002](adr/ADR-0002-deployable-boundaries.md).

## 5. Data ownership

One PostgreSQL server (one Neon project in the cloud, one container locally). Inside it:

| Schema | Owner role | Main tables | Who else may access it |
|---|---|---|---|
| `policy` | `rg_policy` | tenants, api_keys, tenant_policies, audit_log, sandbox_sessions | Nobody. Others ask the Gateway. |
| `webhooks` | `rg_webhooks` | endpoints, subscriptions, event_types, events, deliveries, delivery_attempts, outbox, inbox | Nobody. Job Service uses the internal API and messages. |
| `jobs` | `rg_jobs` | jobs, job_executions, workers, outbox, inbox | Nobody. Webhook Service learns results via events. |
| `simulator` | `rg_simulator` | scenarios, received_requests | Nobody. |

Each service has its own EF Core `DbContext` and its own migrations. Each role is granted privileges only on its own schema, so "don't read another service's tables" is enforced by PostgreSQL, not by convention. See [ADR-0003](adr/ADR-0003-schema-per-service.md) and [DATA_MODEL.md](DATA_MODEL.md).

**Duplicated data, on purpose.** The Job Service stores a copy of the retry policy and the delivery id inside each job. That copy is taken when the job is created. If an endpoint's retry policy changes later, in-flight jobs keep the old policy. This is a documented consistency trade-off, not a bug.

## 6. Communication patterns

| From → To | Style | Contract | Why this style |
|---|---|---|---|
| Client → Gateway | Sync REST, JSON, `/v1` | OpenAPI | Public API. |
| Gateway → Webhook Service | Sync HTTP (YARP proxy) | Same OpenAPI, plus internal identity token | Request/response is what the client is waiting for. |
| Webhook → Job Service | **Async**, RabbitMQ `delivery.requested` | Versioned JSON message (`RelayGrid.Contracts`) | The client must not wait for delivery; Job Service may be down without blocking event acceptance. |
| Job → Webhook Service | Sync internal HTTP `GET /internal/v1/deliveries/{id}/dispatch` | Internal OpenAPI | A query needed *to do the work*: current endpoint URL, enabled flag, payload, signing material. Must be fresh, so it is not cached in the job. |
| Job → Webhook Service | **Async**, `delivery.attempt-completed` | Versioned JSON message | A fact that must be recorded durably even if the Webhook Service is briefly down. |
| Webhook → Job Service | Async `delivery.cancel-requested` | Versioned JSON message | Cancellation is a request that the job owner decides on. |
| Job Service → endpoint | Outbound HTTPS POST | [Standard Webhooks](https://www.standardwebhooks.com/) headers | Interoperable signing; receivers can use existing verification libraries. |

Every message carries `messageId`, `messageType`, `schemaVersion`, `occurredAt`, `tenantId`, `correlationId` and W3C `traceparent`.

## 7. Core event lifecycle (happy path)

```mermaid
sequenceDiagram
  autonumber
  participant C as Client
  participant G as Gateway
  participant W as Webhook Service
  participant DBW as PG schema webhooks
  participant MQ as RabbitMQ
  participant J as Job Service
  participant DBJ as PG schema jobs
  participant E as Endpoint / Simulator

  C->>G: POST /v1/events (API key, Idempotency-Key)
  G->>G: verify key hash, tenant, token bucket
  G->>W: forward + internal identity token
  W->>DBW: BEGIN; insert event; insert deliveries; insert outbox rows; COMMIT
  W-->>C: 202 Accepted {eventId, deliveryIds}
  Note over W,MQ: Outbox relay (separate loop) publishes with publisher confirms
  W->>MQ: delivery.requested
  MQ->>J: delivery.requested
  J->>DBJ: insert job (unique dedup key) + inbox row; ack after COMMIT
  J->>DBJ: claim due job (FOR UPDATE SKIP LOCKED, lease + fencing token)
  J->>W: GET /internal/v1/deliveries/{id}/dispatch
  J->>E: POST signed payload (timeouts, SSRF guard, no redirects)
  E-->>J: 200 OK
  J->>DBJ: insert execution; job → Succeeded; outbox attempt-completed (only if fencing token still valid)
  J->>MQ: delivery.attempt-completed
  MQ->>W: delivery.attempt-completed
  W->>DBW: insert attempt; delivery → Succeeded
```

Key properties:

1. **Durable before acknowledged.** Step 5 (`202`) happens only after the transaction in step 4 commits. If the commit fails, the client gets `503` and should retry with the same `Idempotency-Key`.
2. **The broker is not on the acceptance path.** If RabbitMQ is down, events are still accepted; outbox rows accumulate and drain when the broker returns.
3. **PostgreSQL is the system of record for jobs, RabbitMQ is not.** RabbitMQ moves integration events between services. Scheduling, retries, leases and recovery live in the `jobs` table. A lost or duplicated message cannot lose or duplicate a job because job creation is idempotent and a periodic sweep re-requests deliveries that have no job (see §9). See [ADR-0004](adr/ADR-0004-postgres-job-store.md).

## 8. State machines

Invalid transitions throw a domain error and are also guarded in SQL (`UPDATE … WHERE state IN (…)`) so that two concurrent writers cannot both "win".

### 8.1 Event

Events are **immutable facts**. After `Accepted`, the payload and metadata never change. The status shown in the UI is *derived* from the event's deliveries:

| Derived status | Rule |
|---|---|
| `NoSubscribers` | Zero deliveries were created. |
| `InProgress` | At least one delivery is `Pending` or `Retrying`. |
| `Delivered` | All deliveries are `Succeeded` or `Cancelled`, with at least one `Succeeded`. |
| `PartiallyFailed` | Mix of `Succeeded` and `Failed`/`DeadLettered`. |
| `Failed` | At least one `Failed`/`DeadLettered`, none `Succeeded` (cancelled ones are ignored). |
| `Cancelled` | Every delivery was cancelled. |

*Implemented and unit-tested 2026-10-20 (`EventStatuses.Derive`).*

Storing this as a mutable column on the event would create write contention between deliveries of the same event; deriving it avoids that.

### 8.2 Delivery

```mermaid
stateDiagram-v2
  [*] --> Pending: event accepted
  Pending --> Succeeded: 2xx
  Pending --> Retrying: retryable failure
  Retrying --> Retrying: retryable failure, attempts left
  Retrying --> Succeeded: 2xx
  Pending --> Failed: non-retryable (most 4xx, 3xx, blocked destination)
  Pending --> DeadLettered: retryable failure with max attempts = 1
  Retrying --> Failed: non-retryable
  Retrying --> DeadLettered: attempts exhausted
  Pending --> Cancelled: user cancels
  Retrying --> Cancelled: user cancels
  Failed --> Pending: replay
  DeadLettered --> Pending: replay
  Succeeded --> [*]
  Cancelled --> [*]
```

* `Succeeded` and `Cancelled` are final. `Failed` and `DeadLettered` are final unless a user replays.
* Attempt results can arrive out of order (the outbox relay does not guarantee order). Each result carries `attemptNumber` and the delivery stores `lastAppliedAttempt`; a result with a lower number is recorded as history but does not change state.

### 8.3 Job

```mermaid
stateDiagram-v2
  [*] --> Queued: created (run_at = now)
  Queued --> Running: claimed (lease + token++)
  Running --> Succeeded: handler success
  Running --> Queued: retryable failure (run_at = now + backoff)
  Running --> Queued: lease expired (recovery sweep) / graceful release
  Running --> Failed: non-retryable failure
  Running --> DeadLettered: attempts exhausted
  Queued --> Cancelled: cancel requested
  Succeeded --> [*]
  Failed --> [*]
  DeadLettered --> [*]
  Cancelled --> [*]
```

A `Running` job is never cancelled mid-request in the MVP: cancellation of a running job is recorded as *requested* and takes effect before the next attempt.

## 9. Retry, recovery and failure handling

### 9.1 Outcome classification

| Receiver result | Classification | Delivery effect |
|---|---|---|
| 2xx | Success | `Succeeded` |
| 408, 425, 429 | Retryable (honour `Retry-After`, capped) | `Retrying` |
| 5xx | Retryable (honour `Retry-After` on 503, capped) | `Retrying` |
| Timeout, connection refused, DNS failure, TLS failure | Retryable | `Retrying` |
| Worker crashed or lease expired mid-attempt | **Unknown outcome**, retryable | `Retrying`; attempt recorded as `Unknown` |
| 3xx | Non-retryable (redirects are never followed) | `Failed` |
| Other 4xx (400, 401, 403, 404, 410, 413, 422…) | Non-retryable | `Failed` (410 will later auto-disable the endpoint; planned) |
| Destination blocked by SSRF policy | Non-retryable, security event | `Failed` |

### 9.2 Backoff

Exponential backoff with **full jitter**: `delay(n) = random(0, min(cap, base × 2^(n−1)))`, with a 1-second floor. A `Retry-After` header raises the delay up to `cap` but never beyond it.

| Policy | Max attempts | Base | Cap | Approx. worst-case span | Use |
|---|---|---|---|---|---|
| `standard` (default) | 8 | 30 s | 1 h | about 3–4 h | Real endpoints |
| `demo-fast` | 5 | 1 s | 10 s | under 30 s | Simulator demos |

Jitter spreads retries from many deliveries that failed at the same moment (an endpoint outage), which is the main defence against **retry storms**. A per-endpoint concurrency limit and circuit breaker are planned after the MVP.

### 9.3 Leases and fencing (worker crash safety)

* A worker claims due jobs with one statement: `UPDATE jobs SET state='Running', lease_owner=@w, lease_expires_at=now()+@lease, lease_token=lease_token+1 WHERE id IN (SELECT id FROM jobs WHERE state='Queued' AND run_at<=now() ORDER BY run_at LIMIT @n FOR UPDATE SKIP LOCKED) RETURNING …`. `SKIP LOCKED` lets many workers claim concurrently without blocking each other or claiming the same job.
* Lease duration = attempt timeout + safety margin. The HTTP call's cancellation token fires before the lease expires.
* A **recovery sweep** (scheduled for the earliest lease expiry, see §9.3a) returns `Running` jobs with an expired lease to `Queued` and records an `Unknown` execution.
* Every completion is conditional: `… WHERE id=@id AND lease_token=@token`. A "zombie" worker that lost its lease (long GC pause, network partition) cannot overwrite the new owner's state. Its execution is still recorded, marked `superseded`, because the HTTP request may really have reached the receiver.

### 9.3a Scheduling without constant polling

A naive worker polls `jobs` every second. On a serverless database that is a real cost problem: Neon's free plan suspends compute after 5 idle minutes and allows 100 CU-hours/month, and a compute that never suspends uses about 182 CU-hours/month (verified 2026-10-19, see [DEPLOYMENT_AND_COSTS.md](DEPLOYMENT_AND_COSTS.md)). So the dispatcher is **event-driven with an adaptive timer**:

* A `delivery.requested` message (after the job insert commits) wakes the dispatcher immediately.
* After each claim cycle the dispatcher reads `min(run_at)` of queued jobs and `min(lease_expires_at)` of running jobs, and sleeps until the earlier of the two (or until the next message).
* With nothing queued or running, it does not touch the database. A safety sweep still runs, at a long, configurable interval (default 30 min in cloud, 1 min locally), to catch anything a lost message or crash left behind.
* The outbox relay works the same way: it is signalled in-process after a commit, with the same long safety sweep.

This keeps latency low when work exists and lets the database sleep when the demo is idle. The trade-off is that recovery of a crashed *process* (as opposed to a crashed worker in a multi-worker setup) can wait up to one sweep interval after restart, unless the starting worker runs a sweep at startup, which it does.

### 9.4 Idempotency and duplicates

| Boundary | Mechanism |
|---|---|
| Client → `POST /v1/events` | `Idempotency-Key` header, unique on `(tenant_id, idempotency_key)`, kept 24 h. Same key + same body hash → original response replayed. Same key + different body → `409 Conflict`. |
| Outbox relay → RabbitMQ | At-least-once (publisher confirms, row marked after confirm). A crash between publish and mark causes a re-publish. |
| RabbitMQ → consumers | Inbox table `(consumer, message_id)` written in the same transaction as the handler's effects. Duplicates are acknowledged and skipped. |
| Job creation | Unique `dedup_key` (`delivery:{id}:gen:{replayGeneration}`). |
| RelayGrid → receiver | **At-least-once.** The same delivery can arrive more than once (timeout after the receiver processed it; zombie worker; replay). `webhook-id` is stable across retries and replays so receivers can deduplicate. |

RelayGrid does **not** promise exactly-once delivery. Exactly-once *processing* is achievable only by the receiver deduplicating on `webhook-id`, which the user guide will show.

### 9.5 Failure scenarios

| Scenario | Detection | Recovery | Safe to repeat? | What the user sees | Evidence |
|---|---|---|---|---|---|
| Receiver returns 500 | HTTP status | Backoff retry | Yes (at-least-once) | Delivery `Retrying`, attempt list with status 500 | Attempt span with `http.response.status_code=500`; `relaygrid.delivery.attempts{outcome=retryable}` |
| Receiver slow / timeout | HttpClient timeout | Retry; outcome may be duplicate | Yes | Attempt `Timeout` with duration | Span status error; duration histogram |
| Worker crashes mid-attempt | Lease expiry | Sweep requeues; fencing blocks zombie | Yes | Attempt `Unknown` | Execution row `lease_expired`; worker heartbeat stops |
| Worker graceful shutdown | SIGTERM | Stop claiming, drain until timeout, release unfinished leases | Yes | Nothing, or one `Unknown` attempt | Shutdown log with drained counts |
| RabbitMQ unavailable | Publish/connection failure | Outbox accumulates; client auto-recovery; drain on return | Yes | Deliveries stay `Pending` longer | `relaygrid.outbox.pending` gauge rises |
| RabbitMQ message lost | Sweep finds `Pending` delivery older than N min with no job | Re-emit `delivery.requested` (job dedup prevents doubles) | Yes | Small delay | Sweep log + counter |
| PostgreSQL unavailable | Connection errors; readiness probe | API returns `503` (cannot accept durably); workers pause and back off | Client retries with same key | `503` with `Retry-After` | Readiness `unhealthy`; error logs |
| Poison message | Deserialize/validation error | Reject without requeue → dead-letter queue | n/a | Nothing (operator alert) | DLQ depth; error log with message id |
| Duplicate message | Inbox hit / unique violation | Ack and skip | Yes | Nothing | `relaygrid.messages.duplicates` counter |
| Endpoint outage → retry storm | Many simultaneous failures | Full jitter, worker concurrency cap; circuit breaker planned | Yes | Many `Retrying` | Attempt rate graph |
| Tenant floods API | Token bucket empty | `429` + `Retry-After` | Client retries later | `429` with `RateLimit` headers | `relaygrid.ratelimit.rejected` |
| Replay of failed delivery | User action | New generation → new job | Yes, intentionally | Delivery back to `Pending`, replay count | Audit log entry |

### 9.6 Ordering

RelayGrid does **not** guarantee delivery order, not even per endpoint, because retries reorder deliveries by design. Each payload includes `occurredAt` and the event id so receivers can order or ignore stale updates. Ordered delivery per endpoint is an explicitly deferred feature.

## 10. Security boundaries (summary)

Full detail in [SECURITY.md](SECURITY.md).

* Only the Gateway is public. It authenticates API keys (`SHA-256` hash of a 256-bit random secret, constant-time compare), resolves the tenant, applies rate limits, and forwards a short-lived signed **internal identity token**. Internal services reject requests without a valid token, so bypassing the Gateway does not bypass authentication.
* Every tenant-owned row has `tenant_id`. EF Core global query filters bind to the current tenant; cross-tenant ids return `404`, never `403`, so ids cannot be probed. PostgreSQL Row-Level Security is a planned defence-in-depth step.
* Outbound requests go through an **SSRF-guarded HttpClient**: HTTPS only (HTTP only for allow-listed local hosts in Development), destination IP checked *at connect time* after DNS resolution (defeats DNS rebinding), private/loopback/link-local/metadata/CGNAT ranges blocked, no redirects, bounded body sizes and timeouts.
* In the **public demo**, sandbox tenants can only deliver to the Simulator. RelayGrid cannot be used as an open relay.

## 11. Observability

* OpenTelemetry SDK in every service: ASP.NET Core, HttpClient, Npgsql, RabbitMQ.Client instrumentation, plus custom spans `relaygrid.event.accept`, `relaygrid.outbox.publish`, `relaygrid.job.execute`, `relaygrid.delivery.attempt`.
* **Trace continuity across async hops:** the `traceparent` is stored in outbox rows and job rows at write time, so a publish (and an attempt hours later) continues or links to the original request's trace. Retries hours later use span *links* rather than parent/child, so traces stay a sensible size.
* Metrics (names follow OTel semantic conventions where they exist): `relaygrid.delivery.attempts` (counter: outcome, status class), `relaygrid.delivery.duration` (histogram), `relaygrid.jobs.due` (gauge), `relaygrid.jobs.claim_lag` (histogram), `relaygrid.outbox.pending` (gauge), `relaygrid.ratelimit.rejected` (counter), `relaygrid.worker.active` (gauge).
* Logs: `ILogger` structured logs exported via OTLP; JSON console locally. Correlation id, trace id, tenant id on every log scope. Payload bodies and secrets are never logged.
* *Implemented 2026-10-20 (commit dea104b):* `RelayGrid.Observability`; trace continuity verified by `DeliveryPipelineTests.One_event_is_one_trace_…` (5 named spans in one trace; attempt trace id = request trace id). Telemetry is exported only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
* The dashboard's Observability views are computed from **RelayGrid's own records** (attempts, jobs, worker heartbeats) and link out to the trace viewer by trace id. They never show invented numbers. Seeded demo data is flagged `is_sample = true` and labelled in the UI.
* Local: `grafana/otel-lgtm` (Grafana, Tempo, Loki, Prometheus, collector in one container) under a Compose profile. Cloud: Grafana Cloud free tier if limits allow (see [DEPLOYMENT_AND_COSTS.md](DEPLOYMENT_AND_COSTS.md)).

## 12. Health, readiness, shutdown

* `/health/live`: process is up (no dependency checks, so a slow database does not cause restart loops).
* `/health/ready`: can do useful work. Webhook Service: PostgreSQL reachable (RabbitMQ **not** required, because of the outbox). Job Service: PostgreSQL reachable; reports RabbitMQ consumer state as degraded rather than failed.
* Graceful shutdown: hosts honour `SIGTERM`, stop accepting/claiming, drain in-flight work within a configured timeout, then release leases.

## 13. Consistency trade-offs (explicit)

| Where | Model | Consequence |
|---|---|---|
| Event + deliveries + outbox | Strongly consistent (one transaction) | Accepted events always have their deliveries. |
| Delivery state vs. job state | Eventually consistent (via events, typically milliseconds) | For a brief window the job can be `Succeeded` while the delivery still shows `Pending`. |
| Retry policy | Snapshot at job creation | Policy edits do not affect in-flight jobs. |
| API key revocation | Cached in the Gateway for ≤ 30 s (target; invalidated via Redis pub/sub) | A revoked key can work for up to the cache TTL if pub/sub fails. |
| Rate limits | Coordinated across Gateway instances via Redis; per-instance fallback if Redis is down | During a Redis outage the effective limit is `limit × instances`. Documented, tested. |

## 14. Deployment architecture

Local: Docker Compose (Postgres, RabbitMQ, Redis, optional observability profile, plus the four services as separate containers). Cloud: see [DEPLOYMENT_AND_COSTS.md](DEPLOYMENT_AND_COSTS.md).

The same modules support two **deployment topologies** without code changes, which is the practical demonstration of §2:

| Topology | Processes | Used for |
|---|---|---|
| **Distributed** | gateway, webhook-service, job-service, simulator (4 containers) | Local development, integration/E2E tests, any host with enough always-on capacity |
| **Consolidated** (`RelayGrid.AllInOne` host) | One process hosting all four modules, still with separate schemas, DbContexts and RabbitMQ messages between modules | Free hosts that allow only one always-on or one sleeping container |

The consolidated host is not a shortcut around the boundaries: modules still talk through the broker and internal HTTP contracts (loopback). It removes only the extra processes. Whether we need it depends on the hosting decision in [DEPLOYMENT_AND_COSTS.md](DEPLOYMENT_AND_COSTS.md) (open question Q2).

## 15. Key decisions

See [DECISIONS.md](DECISIONS.md) for the index and [adr/](adr/) for full records.
