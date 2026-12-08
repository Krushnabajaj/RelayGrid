# Service Catalog

> **Status: PROPOSED (2026-10-19). No service exists yet.** Run commands and test names are placeholders until the service is built; this file will be updated as each one lands.

## gateway

> **Status 2026-10-20: implemented and tested** (M2). Project: `src/Gateway/RelayGrid.Gateway` (+ Policy module `src/Services/PolicyService/RelayGrid.Policy`) · port 5100 · schema `policy` · serves the dashboard from `Gateway:WebRoot` · explorer `/scalar` (Development). Details: docs/worklog/gateway.md.

| | |
|---|---|
| Purpose | Single public entry point (Gatekeeper). Hosts the Policy module. |
| Responsibilities | Route `/v1/*` to services (YARP); API key and sandbox-session authentication; tenant resolution; token-bucket rate limiting; correlation id; mint internal identity tokens; API key, tenant policy and audit APIs (Policy module). |
| Dependencies | PostgreSQL (`policy`), Redis (rate limits, key cache, revocation pub/sub). Webhook Service and Simulator as upstreams. |
| Public API | `POST /v1/sandbox` · `GET/POST /v1/api-keys` · `POST /v1/api-keys/{id}:rotate` · `DELETE /v1/api-keys/{id}` · `GET /v1/policy` · `GET /v1/audit-log` · proxy (deny by default, `Edge/RouteScopes.cs`) for `/v1/endpoints`, `/v1/events`, `/v1/event-types`, `/v1/deliveries`, `/v1/simulator`, `/v1/jobs`, `/v1/workers`, `/v1/stats` |
| Owns data | `policy` schema |
| Config | `ConnectionStrings__Policy`, `Redis__Connection`, `Policy__*` (tenant defaults, `SimulatorBaseUrl`), `Gateway__*` (key-write bucket, sandbox creations, `WebRoot`), `RG_IDENTITY_PRIVATE_KEY`, `ReverseProxy__Clusters__*` |
| Health | `/health/live`; `/health/ready` (PostgreSQL; Redis reported degraded, not failed) |
| Limitations | Policy module shares the Gateway's process and failure domain (ADR-0002). |

## webhook-service

> **Status 2026-10-20: implemented and tested** (RG-010 to RG-018, M3, M4): endpoints, subscriptions, idempotent event acceptance, outbox relay (batched confirms), concurrent attempt-result consumer, replay, cancel, lost-message sweep, stats and event types. The tenant comes from the Gateway's identity token. Development-only API explorer at `/scalar`.
> Project: `src/Services/WebhookService/RelayGrid.WebhookService` · Local URL: `http://localhost:5101` · OpenAPI (Development): `/openapi/v1.json`
> Migrate: `dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService -- migrate` · Run: `dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService` (load `.env` first, see DEPLOYMENT.md)
> Tests: `tests/UnitTests/WebhookService`, `tests/IntegrationTests/WebhookService`

| | |
|---|---|
| Purpose | HookRelay core domain. |
| Responsibilities | Endpoints (with SSRF validation and encrypted signing secrets), event types, subscriptions, event acceptance with idempotency, delivery fan-out, outbox relay, consume attempt results, replay, cancellation, delivery history queries, stats queries. |
| Dependencies | PostgreSQL (`webhooks`), RabbitMQ (publish via outbox; consume `delivery.attempt-completed`). |
| Public API (via Gateway) | `POST/GET/PATCH/DELETE /v1/endpoints`, `POST /v1/endpoints/{id}/secret:rotate`, `POST/GET/DELETE /v1/endpoints/{id}/subscriptions`, `POST /v1/events` (`Idempotency-Key`), `GET /v1/events`, `GET /v1/events/{id}`, `GET /v1/deliveries?state=&endpointId=&cursor=`, `GET /v1/deliveries/{id}` (with attempts), `POST /v1/deliveries/{id}:replay`, `POST /v1/deliveries/{id}:cancel`, `GET /v1/stats/overview?window=1h|24h|7d`, `GET /v1/event-types` |
| Internal API | `GET /internal/v1/deliveries/{id}/dispatch` (Job Service only) |
| Messages out | `delivery.requested` v1, `delivery.cancel-requested` v1 |
| Messages in | `delivery.attempt-completed` v1 |
| Owns data | `webhooks` schema |
| Health | ready = PostgreSQL reachable (RabbitMQ not required thanks to the outbox) |
| Pagination | Cursor-based (`created_at`, `id`) for events and deliveries; page size ≤ 100 |

## job-service

> **Status 2026-10-20: implemented and tested** (RG-013 to RG-016, E2E RG-018). Project: `src/Services/JobProcessingService/RelayGrid.JobProcessingService` · port 5102 · schema `jobs` · explorer `/scalar` (Development). Migrate: `dotnet run --project … -- migrate`.

| | |
|---|---|
| Purpose | TaskForge: durable job execution. |
| Responsibilities | Consume `delivery.requested` → create job (idempotent); dispatcher with adaptive timer; `SKIP LOCKED` claims; leases and fencing tokens; `webhook.deliver` handler (fetch dispatch spec, sign, SSRF-guarded POST, classify outcome); backoff scheduling; dead-lettering; lease recovery sweep; worker heartbeat; graceful drain; cancellation; job query API. |
| Dependencies | PostgreSQL (`jobs`), RabbitMQ, Webhook Service internal API, outbound HTTPS. |
| API (via Gateway) | `GET /v1/jobs?state=`, `GET /v1/jobs/{id}` (with executions), `POST /v1/jobs/{id}:cancel`, `GET /v1/workers`, `GET /v1/stats/queue` |
| Messages out | `delivery.attempt-completed` v1 |
| Messages in | `delivery.requested` v1, `delivery.cancel-requested` v1 |
| Owns data | `jobs` schema |
| Config | `Worker__Concurrency` (default 8), `Worker__ClaimBatchSize`, `Worker__MaxConcurrentPerEndpoint` (default 4), `Worker__LeaseDuration`, `Worker__SafetySweepInterval`, `Worker__DrainTimeout`, `Outbound__*` limits, `RG_IDENTITY_PUBLIC_KEY` |
| Health | live; ready = PostgreSQL reachable; RabbitMQ consumer state reported as degraded |

## simulator

> **Status 2026-10-20: implemented and tested** (RG-017; end to end with the real Job Service in `DeliveryPipelineTests`). Project: `src/Services/FailureSimulator/RelayGrid.FailureSimulator` · port 5103 · schema `simulator`. Details: docs/worklog/simulator.md.

| | |
|---|---|
| Purpose | APIForge: a controlled receiver that makes failures visible. |
| Responsibilities | Scenario CRUD per tenant; receive webhooks at `/hooks/{scenarioId}`; verify Standard Webhooks signatures; respond per scenario (status, delay ≤ 30 s, timeout, fail-first-N, flaky %, status sequence); record received requests (metadata only); expected-vs-actual results API. |
| Dependencies | PostgreSQL (`simulator`). |
| API (via Gateway) | `POST/GET/DELETE /v1/simulator/scenarios`, `GET /v1/simulator/scenarios/{id}/requests` |
| Inbound hook URL | `POST /hooks/{scenarioId}`, unauthenticated by design (the unguessable scenario id plus optional signature verification). The planned cloud protection (network policy or a secret path segment) is not built. |
| Owns data | `simulator` schema |
| Security | Never makes outbound requests. Bounded delays and request sizes. Data expires after 24 h. |

## Shared libraries (`src/BuildingBlocks`)

Created only when a second service needs the code.

| Library | Contents |
|---|---|
| `RelayGrid.Contracts` | Versioned integration message records and their JSON schema snapshots. No domain logic. |
| `RelayGrid.Messaging` | RabbitMQ connection management, outbox relay (batched publisher confirms), inbox, consumer base with per-consumer concurrency and dead-lettering. |
| `RelayGrid.Observability` | OpenTelemetry setup (traces, metrics, logs; exported only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set), `ActivitySource`/`Meter` names, histogram buckets, correlation middleware. |
| `RelayGrid.Outbound` | SSRF-guarded `HttpClient` handler (checked at connect time), blocked address ranges, Standard Webhooks signer/verifier. |
| `RelayGrid.Security` | Internal identity tokens (ES256): the Gateway's issuer, the services' verifier, and `TenantIdentity`, which resolves the tenant on `/v1` routes. |
