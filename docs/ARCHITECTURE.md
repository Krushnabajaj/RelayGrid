# RelayGrid architecture

This document describes the system as built. Things that are designed but not built are listed in [section 15](#15-not-built).

## 1. What the system does, in one paragraph

A developer registers an **endpoint** (a URL they own) and **subscribes** it to event types. Their application sends RelayGrid an **event**. RelayGrid stores the event durably, then answers `202 Accepted`. For every matching subscription it creates a **delivery**, and a background worker POSTs the signed event to the endpoint. Every try is an **attempt**. Failed attempts are retried with exponential backoff and jitter; when retries run out the delivery is **dead-lettered** and can be **replayed**. The dashboard shows every step, and OpenTelemetry traces connect the original API call to each attempt.

**Accepted is not delivered.** `202 Accepted` means "your event is stored and will be delivered at least once if the endpoint succeeds within the retry policy". It does not mean the receiver got it. Delivery success is visible only on the delivery record.

## 2. Vocabulary: module, service, deployable, microservice

| Term | Meaning here | RelayGrid example |
|---|---|---|
| **Logical module** | Code with a clear responsibility and an interface, compiled into some host. No separate process. | The *Policy* module (API keys, tenant policies), a class library hosted inside the Gateway process. |
| **Independently executable service** | Its own process with its own entry point; can be started and stopped alone. | `job-service` worker. |
| **Separately deployed service** | An executable service with its own deployment unit (container image, scaling settings). | `webhook-service` as its own container. |
| **Microservice** | A separately deployed service that also *exclusively owns its data* and has its own operational responsibility (health, alerts). | `webhook-service` owns schema `webhooks`; no other service can read those tables. |

A module can become a microservice later without rewriting its domain code, because module boundaries are already enforced by separate projects, separate DbContexts and separate database schemas.

## 3. System context

```mermaid
flowchart LR
  dev["Developer / client app"] -- "REST + API key" --> gw
  ui["Dashboard (React, served by the Gateway)"] -- "REST + API key" --> gw

  subgraph RelayGrid
    gw["Gateway<br/>(YARP + Policy module)"]
    wh["Webhook Service<br/>(HookRelay)"]
    js["Job Service<br/>(TaskForge worker)"]
    sim["Failure Simulator<br/>(APIForge)"]
    pg[("PostgreSQL<br/>schema per service")]
    mq{{"RabbitMQ<br/>integration events"}}
    rd[("Redis<br/>rate-limit buckets, key revocation")]
    otel["OTel collector → traces/metrics/logs<br/>(TracePilot)"]
  end

  gw -- "HTTP + signed identity token" --> wh
  gw -- "HTTP + signed identity token" --> js
  gw -- "HTTP + signed identity token" --> sim
  gw --> rd
  gw --> pg
  wh --> pg
  wh -- "outbox relay" --> mq
  mq -- "delivery.requested" --> js
  js --> pg
  js -- "attempt-completed (outbox)" --> mq
  mq --> wh
  js -- "GET dispatch spec (internal token)" --> wh
  js -- "signed POST" --> sim
  js -- "signed POST (SSRF-guarded)" --> ext["Customer endpoint<br/>(public HTTPS)"]
  sim --> pg
  gw & wh & js & sim -. OTLP .-> otel
```

**How to read it:** solid arrows are runtime calls. Clients and the dashboard only talk to the Gateway. The Simulator's hook URL is called by the Job Service; its management API is reached through the Gateway. PostgreSQL is one server, but each service connects with its own database role that can only see its own schema.

## 4. Service boundaries and deployables

| Logical capability | Module name | Hosted in | Deployable? | Owns data | Why this boundary |
|---|---|---|---|---|---|
| Edge: routing, authentication, rate limits, correlation | Gatekeeper | `gateway` | Yes | n/a | Single public entry point; hot path; scales with request volume. |
| API keys, tenant policy, quotas, audit log | Gatekeeper | `gateway` (Policy module, separate library) | **No, module** | `policy` | Every request needs key validation; an in-process lookup avoids a network hop per request. Extraction trigger: admin features need an independent release cadence, or a second consumer of policy data appears. |
| Endpoints, subscriptions, events, deliveries, attempts | HookRelay | `webhook-service` | Yes | `webhooks` | Core domain. Request-driven API plus an outbox relay. |
| Durable jobs, leases, retries, worker health | TaskForge | `job-service` | Yes | `jobs` | Long-running outbound I/O with a different scaling and failure profile from the API. |
| Controlled test receiver, failure scenarios | APIForge | `simulator` | Yes | `simulator` | Security isolation: it receives traffic and never shares a process with code holding tenant secrets. |
| Telemetry setup, conventions, dashboard views | TracePilot | Shared library + Grafana + dashboard pages | **No, library** | n/a | No business data of its own. A separate service would be operational cost with no responsibility. |
| Developer dashboard and landing page | n/a | Static files served by the Gateway (`Gateway:WebRoot`) | Built into the Gateway image | n/a | Pure client of the public API; one origin means no CORS. |

So RelayGrid has **4 backend deployables, a static dashboard and 3 infrastructure dependencies**, not seven services. See [ADR-0002](adr/ADR-0002-deployable-boundaries.md).

## 5. Data ownership

One PostgreSQL server. Inside it:

| Schema | Owner role | Tables | Who else may access it |
|---|---|---|---|
| `policy` | `rg_policy` | tenants, api_keys, tenant_policies, audit_log | Nobody. Others ask the Gateway. |
| `webhooks` | `rg_webhooks` | endpoints, subscriptions, events, deliveries, delivery_attempts, outbox, inbox | Nobody. The Job Service uses the internal API and messages. |
| `jobs` | `rg_jobs` | jobs, job_executions, workers, outbox, inbox | Nobody. The Webhook Service learns results through messages. |
| `simulator` | `rg_simulator` | scenarios, received_requests | Nobody. |

Each service has its own EF Core `DbContext` and its own migrations. Each role is granted privileges only on its own schema, so "don't read another service's tables" is enforced by PostgreSQL, not by convention. See [ADR-0003](adr/ADR-0003-schema-per-service.md) and [DATA_MODEL.md](DATA_MODEL.md).

**Duplicated data, on purpose.** Each job stores the delivery id, endpoint id and retry policy name, copied when the job is created. If an endpoint's retry policy changes later, in-flight jobs keep the old policy. This is a documented consistency trade-off.

## 6. Communication patterns

| From → To | Style | Contract | Why this style |
|---|---|---|---|
| Client → Gateway | Sync REST, JSON, `/v1` | OpenAPI | Public API. |
| Gateway → Webhook Service, Job Service, Simulator | Sync HTTP (YARP proxy) | Same OpenAPI, plus a signed internal identity token | Request/response is what the client is waiting for. |
| Webhook → Job Service | **Async**, RabbitMQ `delivery.requested` | Versioned JSON message (`RelayGrid.Contracts`) | The client must not wait for delivery; the Job Service may be down without blocking event acceptance. |
| Job → Webhook Service | Sync internal HTTP `GET /internal/v1/deliveries/{id}/dispatch` | Internal contract, shared service token | A query needed *to do the work*: current endpoint URL, enabled flag, payload, signing material. It must be fresh, so it is not cached in the job. |
| Job → Webhook Service | **Async**, `delivery.attempt-completed` | Versioned JSON message | A fact that must be recorded durably even if the Webhook Service is briefly down. |
| Webhook → Job Service | Async `delivery.cancel-requested` | Versioned JSON message | Cancellation is a request; the Job Service decides what happens to the job. |
| Job Service → endpoint | Outbound HTTPS POST | [Standard Webhooks](https://www.standardwebhooks.com/) headers | Interoperable signing; receivers can use existing verification libraries. |

Every message carries a message id, message type, schema version, timestamp, tenant id and W3C `traceparent`.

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
  G->>G: verify key hash, tenant, token bucket, daily quota
  G->>W: forward + signed identity token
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
  J->>DBJ: insert execution; job → succeeded; outbox attempt-completed (only if fencing token still valid)
  J->>MQ: delivery.attempt-completed
  MQ->>W: delivery.attempt-completed
  W->>DBW: insert attempt; delivery → succeeded
```

Key properties:

1. **Durable before acknowledged.** Step 5 (`202`) happens only after the transaction in step 4 commits. If the database is unreachable, the client gets `503` with `Retry-After` and should retry with the same `Idempotency-Key`.
2. **The broker is not on the acceptance path.** If RabbitMQ is down, events are still accepted; outbox rows accumulate and drain when the broker returns.
3. **PostgreSQL is the system of record for jobs, RabbitMQ is not.** RabbitMQ moves integration events between services. Scheduling, retries, leases and recovery live in the `jobs` table. A lost or duplicated message cannot lose or duplicate a job, because job creation is idempotent and a periodic sweep re-requests deliveries that have no job (see §9.5). See [ADR-0004](adr/ADR-0004-postgres-job-store.md).

## 8. State machines

Invalid transitions throw a domain error and are also guarded in SQL (`UPDATE … WHERE state IN (…)`), so two concurrent writers cannot both "win".

### 8.1 Event

Events are **immutable facts**. After acceptance, the payload and metadata never change. The status shown in the API and UI is *derived* from the event's deliveries (`EventStatuses.Derive`):

| Derived status | Rule |
|---|---|
| `no_subscribers` | Zero deliveries were created. |
| `in_progress` | At least one delivery is not final. |
| `delivered` | All deliveries are `succeeded` or `cancelled`, with at least one `succeeded`. |
| `partially_failed` | A mix of `succeeded` and `failed`/`dead_lettered`. |
| `failed` | At least one `failed`/`dead_lettered`, none `succeeded` (cancelled ones are ignored). |
| `cancelled` | Every delivery was cancelled. |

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

* `Succeeded` and `Cancelled` are final. `Failed` and `DeadLettered` are final unless a user replays. A replay starts a new generation with its own job.
* Attempt results can arrive out of order (the outbox relay and concurrent consumers do not guarantee order). Each result carries its attempt number and generation, and the delivery stores `last_applied_attempt`. A late or superseded result is recorded as history but does not change state. The result handler locks the delivery row (`FOR UPDATE`), so concurrent results for one delivery take turns.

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

A `Running` job is never cancelled mid-request. Cancelling a running job is recorded as *requested*, and the job ends as `Cancelled` instead of being retried.

## 9. Retry, recovery and failure handling

### 9.1 Outcome classification

| Receiver result | Classification | Delivery effect |
|---|---|---|
| 2xx | Success | `Succeeded` |
| 408, 425, 429 | Retryable (honours `Retry-After`, capped) | `Retrying` |
| 5xx | Retryable (honours `Retry-After`, capped) | `Retrying` |
| Timeout, connection refused, DNS failure, TLS failure | Retryable | `Retrying` |
| Worker crashed or lease expired mid-attempt | **Unknown outcome**, retryable | `Retrying`; execution recorded as `lease_expired` |
| 3xx | Non-retryable (redirects are never followed) | `Failed` |
| Other 4xx (400, 401, 403, 404, 410, 413, 422…) | Non-retryable | `Failed` |
| Destination blocked by the SSRF guard | Non-retryable, security event | `Failed`, attempt outcome `blocked` |

### 9.2 Backoff

Exponential backoff with **full jitter**: `delay(n) = random(0, min(cap, base × 2^(n−1)))`, with a 1-second floor. A `Retry-After` header raises the delay up to `cap` but never beyond it.

| Policy | Max attempts | Base | Cap | Approx. worst-case span | Use |
|---|---|---|---|---|---|
| `standard` (default) | 8 | 30 s | 1 h | about 3 to 4 h | Real endpoints |
| `demo-fast` | 5 | 1 s | 10 s | under 30 s | Simulator demos |

Jitter spreads retries from many deliveries that failed at the same moment (an endpoint outage), which is the main defence against **retry storms**. A per-endpoint concurrency limit (`Worker:MaxConcurrentPerEndpoint`, default 4) stops one slow or failing endpoint from taking every worker.

### 9.3 Leases and fencing (worker crash safety)

* A worker claims due jobs with one statement: `UPDATE jobs SET state='running', lease_owner=@w, lease_expires_at=now()+@lease, lease_token=lease_token+1 WHERE id IN (SELECT id FROM jobs WHERE state='queued' AND run_at<=now() ORDER BY run_at LIMIT @n FOR UPDATE SKIP LOCKED) RETURNING …`. `SKIP LOCKED` lets many workers claim concurrently without blocking each other or claiming the same job.
* The lease (default 60 s) is longer than the longest attempt (dispatch lookup plus endpoint timeout of at most 30 s). The HTTP call's cancellation token fires before the lease expires.
* A **recovery sweep** returns `running` jobs with an expired lease to `queued` and records a `lease_expired` execution.
* Every completion is conditional: `… WHERE id=@id AND lease_token=@token`. A "zombie" worker that lost its lease (long GC pause, network partition) cannot overwrite the new owner's state. Its execution is still recorded, marked `superseded`, because the HTTP request may really have reached the receiver.

### 9.4 Scheduling without constant polling

A naive worker polls `jobs` every second. That keeps the database busy even when there is nothing to do, and stops a serverless PostgreSQL from ever suspending. So the dispatcher is **event-driven with an adaptive timer**:

* A `delivery.requested` message (after the job insert commits) wakes the dispatcher immediately.
* After each claim cycle the dispatcher reads the earliest `run_at` of queued jobs and the earliest `lease_expires_at` of running jobs, and sleeps until the earlier of the two, or until the next signal.
* With nothing queued or running, it does not touch the database. A safety sweep still runs at a configurable interval (`Worker:SafetySweepInterval`, default 1 minute) to catch anything a lost message or crash left behind. A starting worker runs a sweep at once.
* The outbox relay works the same way: it is signalled in-process after a commit, with the same kind of safety sweep. A test proves an idle relay issues no queries until signalled.

### 9.5 Idempotency and duplicates

| Boundary | Mechanism |
|---|---|
| Client → `POST /v1/events` | `Idempotency-Key` header, unique on `(tenant_id, idempotency_key)` for as long as the event is kept. Same key and same body → original response replayed (`Idempotent-Replayed: true`). Same key and different body → `409 Conflict`. |
| Outbox relay → RabbitMQ | At-least-once (publisher confirms, row marked after confirm). A crash between publish and mark causes a re-publish. |
| RabbitMQ → consumers | Inbox table `(consumer, message_id)` written in the same transaction as the handler's effects. Duplicates are acknowledged and skipped. Messages that keep failing are dead-lettered by a quorum-queue delivery limit. |
| Job creation | Unique `dedup_key` per delivery and replay generation. |
| Lost `delivery.requested` | The Webhook Service's pending sweep (every 10 minutes) re-emits the request for deliveries still `pending` after 5 minutes. Job dedup makes this harmless. |
| RelayGrid → receiver | **At-least-once.** The same delivery can arrive more than once (timeout after the receiver processed it; zombie worker; replay). `webhook-id` is stable across retries and replays so receivers can deduplicate. |

RelayGrid does **not** promise exactly-once delivery. Exactly-once *processing* is achievable only by the receiver deduplicating on `webhook-id`.

### 9.6 Failure scenarios

| Scenario | Detection | Recovery | What the user sees | Evidence |
|---|---|---|---|---|
| Receiver returns 500 | HTTP status | Backoff retry | Delivery `retrying`, attempt list with status 500 | Attempt span with the status code; `relaygrid.delivery.attempts{outcome=retryable}` |
| Receiver slow or timing out | Per-endpoint timeout (default 10 s, max 30 s) | Retry; the outcome may be a duplicate | Attempt with error kind `timeout` and its duration | Span status error; `relaygrid.delivery.duration` |
| Worker crashes mid-attempt | Lease expiry | Sweep requeues; fencing blocks the zombie | An extra attempt | Execution row `lease_expired`; worker heartbeat stops |
| Worker graceful shutdown | SIGTERM | Stop claiming, drain for up to 20 s, then cancel and release unfinished leases | Nothing, or one retried attempt | Shutdown log with drained counts |
| RabbitMQ unavailable | Publish or connection failure | Outbox accumulates; client auto-recovery; drain on return | Deliveries stay `pending` longer | Readiness reports `Degraded`; unpublished outbox rows |
| RabbitMQ message lost | Pending sweep | Re-emit `delivery.requested` (job dedup prevents doubles) | A delay of minutes | Sweep log |
| PostgreSQL unavailable | Connection errors; readiness probe | API returns `503` with `Retry-After`; workers back off | `503` | Readiness `Unhealthy`; error logs |
| Poison message | Handler keeps failing | Quorum-queue delivery limit → dead-letter queue | Nothing (operator inspects the DLQ) | `relaygrid.messages.consumed{result=poison}`; DLQ depth |
| Duplicate message | Inbox hit or unique violation | Acknowledge and skip | Nothing | `relaygrid.messages.consumed{result=duplicate}` |
| Endpoint outage | Many simultaneous failures | Full jitter, per-endpoint concurrency limit | Many `retrying` deliveries | Attempt rate graph |
| Tenant floods the API | Token bucket empty | `429` with `Retry-After` and `RateLimit` headers | `429` | `relaygrid.ratelimit.rejected` |
| Replay of a failed delivery | User action | New generation, new job | Delivery back to `pending`, generation shown | Attempt history per generation |

### 9.7 Ordering

RelayGrid does **not** guarantee delivery order, not even per endpoint, because retries reorder deliveries by design. Each payload includes the event id and its timestamp so receivers can order or ignore stale updates.

## 10. Security boundaries (summary)

Full detail in [SECURITY.md](SECURITY.md).

* Clients reach RelayGrid only through the Gateway. It authenticates API keys (SHA-256 hash of a 256-bit random secret, constant-time compare), resolves the tenant, checks scopes, applies rate limits and quotas, and forwards a short-lived ES256-signed **internal identity token**. The services take the tenant only from that token, so calling a service directly does not bypass authentication.
* Every tenant-owned row has `tenant_id`. EF Core named query filters bind to the current tenant; cross-tenant ids return `404`, never `403`, so ids cannot be probed. An architecture test fails the build if public API code disables all query filters.
* Outbound requests go through an **SSRF-guarded HttpClient**: HTTPS only (plain HTTP only for allow-listed hosts in Development), destination IP checked *at connect time* after DNS resolution (defeats DNS rebinding), private, loopback, link-local, metadata and CGNAT ranges blocked, no redirects, bounded response reads and timeouts.
* Sandbox tenants can only register Simulator destinations, so a public instance cannot be used as an open relay.

## 11. Observability

* OpenTelemetry SDK in every service: ASP.NET Core, HttpClient and Npgsql instrumentation, plus RelayGrid's own spans: `publish <message type>` (outbox relay), `process <queue>` (consumers), `deliver webhook` and, for retries, `deliver webhook (retry)`.
* **Trace continuity across async hops:** the `traceparent` is stored in outbox rows and job rows at write time, so a publish, and an attempt minutes later, continue the original request's trace. Retries use span *links* rather than parent/child, so traces stay a sensible size. A test asserts that one event is one trace from the API call to the delivery attempt.
* Metrics: `relaygrid.events.accepted`, `relaygrid.delivery.attempts` (outcome, status class), `relaygrid.delivery.duration`, `relaygrid.jobs.claim_lag`, `relaygrid.messages.published`, `relaygrid.messages.consumed` (processed, duplicate, poison, failed), `relaygrid.ratelimit.rejected`, `relaygrid.ratelimit.degraded`. Histogram buckets are set per unit. No tenant or delivery id is used as a metric label.
* Logs: structured `ILogger` logs, exported over OTLP. Correlation id and trace id on every log scope. Payload bodies and secrets are never logged; a test captures the logs of a full delivery and checks.
* Telemetry is exported only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
* The dashboard's Observability page is computed from **RelayGrid's own records** (attempts, jobs, worker heartbeats) and links to the trace viewer by trace id. It never shows invented numbers.
* Locally, `grafana/otel-lgtm` (Grafana, Tempo, Loki, Prometheus and a collector in one container) runs under the Compose profile `observability`, with a provisioned dashboard. See [DEPLOYMENT.md](DEPLOYMENT.md).

## 12. Health, readiness, shutdown

* `/health/live`: the process is up (no dependency checks, so a slow database does not cause restart loops).
* `/health/ready`: the service can do useful work. Gateway: PostgreSQL reachable; Redis reported as degraded, not failed, because of the in-process fallback. Webhook Service: PostgreSQL reachable; RabbitMQ **not** required, because of the outbox. Job Service: PostgreSQL reachable; RabbitMQ consumer state reported as degraded.
* Graceful shutdown: hosts honour `SIGTERM`, stop accepting or claiming, drain in-flight work within a configured timeout, then release leases. Both paths (finish within the drain, cancel and release after it) are tested.

## 13. Consistency trade-offs

| Where | Model | Consequence |
|---|---|---|
| Event + deliveries + outbox | Strongly consistent (one transaction) | Accepted events always have their deliveries. |
| Delivery state vs. job state | Eventually consistent (via messages, typically milliseconds) | For a brief window the job can be `succeeded` while the delivery still shows `pending`. |
| Retry policy | Snapshot at job creation | Policy edits do not affect in-flight jobs. |
| API key revocation | Cached in each Gateway instance for at most 30 s, invalidated through Redis pub/sub | A revoked key can work for up to the cache TTL on another instance if pub/sub fails. |
| Rate limits | Coordinated across Gateway instances through Redis; per-instance fallback if Redis is down | During a Redis outage the effective limit is `limit × instances`. Tested. |

## 14. Deployment

Locally, Docker Compose runs PostgreSQL, RabbitMQ and Redis (plus the optional observability profile), and the four services run either on the host (`scripts/development/start-local.sh`) or as containers (the `app` Compose profile). See [DEPLOYMENT.md](DEPLOYMENT.md).

## 15. Not built

Designed or considered, but not part of the code:

* A consolidated single-process host that runs all four modules together for small hosting plans.
* A circuit breaker per endpoint, and automatic disabling of an endpoint that answers 410.
* PostgreSQL Row-Level Security as a second layer of tenant isolation.
* Ordered delivery per endpoint.
* Retention jobs for events, deliveries, attempts, outbox and inbox rows (only sandbox tenants and expired Simulator scenarios are purged).
* The short-lived browser session token from [ADR-0009](adr/ADR-0009-public-demo-sandbox-tenants.md).

## 16. Key decisions

See [adr/README.md](adr/README.md) for the index of architecture decision records.
