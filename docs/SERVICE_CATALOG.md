# Service catalog

Four backend services, five shared libraries and the dashboard. Ports are the local defaults used by `scripts/development/start-local.sh` and the `app` Compose profile. Every service has a Development-only API explorer at `/scalar` and serves `/health/live` and `/health/ready`.

## gateway

Project: `src/Gateway/RelayGrid.Gateway` (with the Policy module `src/Services/PolicyService/RelayGrid.Policy`) · port 5100 · schema `policy`.

| | |
|---|---|
| Purpose | Single public entry point (Gatekeeper). Hosts the Policy module and serves the built dashboard. |
| Responsibilities | Route `/v1/*` to services (YARP, deny by default); API key authentication and scopes; tenant resolution; token-bucket rate limits and daily quotas; body size limits; correlation ids; minting internal identity tokens; API key, sandbox, tenant policy and audit APIs (Policy module). |
| Dependencies | PostgreSQL (`policy`), Redis (rate limits, quotas, key revocation pub/sub). Webhook Service, Job Service and Simulator as upstreams. |
| Public API | `POST /v1/sandbox` · `GET/POST /v1/api-keys` · `POST /v1/api-keys/{id}:rotate` · `DELETE /v1/api-keys/{id}` · `GET /v1/policy` · `GET /v1/audit-log` · proxied: `/v1/endpoints`, `/v1/events`, `/v1/event-types`, `/v1/deliveries`, `/v1/stats`, `/v1/jobs`, `/v1/workers`, `/v1/simulator` |
| Owns data | `policy` schema |
| Config | `ConnectionStrings__Policy`, `Redis__Connection`, `Policy__*` (tenant defaults, `SimulatorBaseUrl`), `Gateway__*` (key-write bucket, sandbox creations per hour, `WebRoot`), `RG_IDENTITY_PRIVATE_KEY`, `ReverseProxy__Clusters__*` |
| Health | ready = PostgreSQL reachable; Redis reported as degraded, not failed |
| Commands | `-- migrate` applies the `policy` migrations; the project also has admin commands for tenants and policies (`GatewayCommands.cs`) |
| Tests | `tests/UnitTests/Gateway`, `tests/IntegrationTests/Gateway` |
| Limitations | The Policy module shares the Gateway's process and failure domain ([ADR-0002](adr/ADR-0002-deployable-boundaries.md)). |

## webhook-service

Project: `src/Services/WebhookService/RelayGrid.WebhookService` · port 5101 · schema `webhooks` · OpenAPI (Development): `/openapi/v1.json`.

| | |
|---|---|
| Purpose | HookRelay, the core domain. |
| Responsibilities | Endpoints (URL policy, encrypted and rotatable signing secrets), subscriptions, idempotent event acceptance, delivery fan-out, outbox relay with batched publisher confirms, consuming attempt results, replay, cancellation, lost-message sweep, delivery history, event types and stats queries. |
| Dependencies | PostgreSQL (`webhooks`), RabbitMQ (publish through the outbox; consume `delivery.attempt-completed`). |
| Public API (through the Gateway) | `POST/GET/PATCH/DELETE /v1/endpoints`, `POST /v1/endpoints/{id}/secret:rotate`, `POST/GET/DELETE /v1/endpoints/{id}/subscriptions`, `POST /v1/events` (`Idempotency-Key`), `GET /v1/events`, `GET /v1/events/{id}`, `GET /v1/deliveries?state=&endpointId=&cursor=`, `GET /v1/deliveries/{id}` (with attempts), `POST /v1/deliveries/{id}:replay`, `POST /v1/deliveries/{id}:cancel`, `GET /v1/event-types`, `GET /v1/stats/overview?window=1h\|24h\|7d` |
| Internal API | `GET /internal/v1/deliveries/{id}/dispatch` (Job Service only, shared service token) |
| Messages out | `delivery.requested` v1, `delivery.cancel-requested` v1 |
| Messages in | `delivery.attempt-completed` v1 (8 concurrent handlers) |
| Owns data | `webhooks` schema |
| Config | `ConnectionStrings__Webhooks`, `RG_WEBHOOKS_DB_PASSWORD`, `RG_SECRETS_KEY`, `RG_INTERNAL_TOKEN`, `RG_IDENTITY_PUBLIC_KEY`, `RabbitMq__*`, `Messaging__PendingSweep__*`, `Endpoints__AllowInsecureHosts` |
| Health | ready = PostgreSQL reachable (RabbitMQ not required, thanks to the outbox) |
| Pagination | Cursor-based (`created_at`, `id`) for endpoints, events and deliveries; page size at most 100 |
| Tests | `tests/UnitTests/WebhookService`, `tests/IntegrationTests/WebhookService`, `tests/IntegrationTests/Messaging`, `tests/IntegrationTests/EndToEnd` |

## job-service

Project: `src/Services/JobProcessingService/RelayGrid.JobProcessingService` · port 5102 · schema `jobs`.

| | |
|---|---|
| Purpose | TaskForge, durable job execution. |
| Responsibilities | Consume `delivery.requested` and create a job (idempotent); event-driven dispatcher with an adaptive timer; `SKIP LOCKED` claims; leases and fencing tokens; the `webhook.deliver` handler (fetch dispatch spec, sign, SSRF-guarded POST, classify the outcome); backoff scheduling; dead-lettering; lease recovery; per-endpoint concurrency limit; worker heartbeats; graceful drain; cancellation; job and worker queries. |
| Dependencies | PostgreSQL (`jobs`), RabbitMQ, the Webhook Service internal API, outbound HTTPS. |
| API (through the Gateway) | `GET /v1/jobs?state=`, `GET /v1/jobs/{id}` (with executions), `GET /v1/workers`, `GET /v1/stats/queue` |
| Messages out | `delivery.attempt-completed` v1 |
| Messages in | `delivery.requested` v1 (8 concurrent handlers), `delivery.cancel-requested` v1 |
| Owns data | `jobs` schema |
| Config | `Worker__Concurrency` (default 8), `Worker__ClaimBatchSize` (8), `Worker__MaxConcurrentPerEndpoint` (4), `Worker__LeaseDuration` (60 s), `Worker__SafetySweepInterval` (1 min), `Worker__DrainTimeout` (20 s), `Worker__HeartbeatInterval` (15 s), `RG_INTERNAL_TOKEN`, `RG_IDENTITY_PUBLIC_KEY` |
| Health | ready = PostgreSQL reachable; RabbitMQ consumer state reported as degraded |
| Tests | `tests/UnitTests/JobProcessingService`, `tests/IntegrationTests/JobProcessingService`, `tests/IntegrationTests/EndToEnd` |

## simulator

Project: `src/Services/FailureSimulator/RelayGrid.FailureSimulator` · port 5103 · schema `simulator`.

| | |
|---|---|
| Purpose | APIForge, a controlled receiver that makes failures visible. |
| Responsibilities | Scenario management per tenant; receive webhooks at `/hooks/{scenarioId}`; verify Standard Webhooks signatures; answer per scenario (always OK, always fail, fail first N, flaky percentage, slow, timeout, status sequence); record received requests (metadata only); expected-versus-actual report. |
| Dependencies | PostgreSQL (`simulator`). |
| API (through the Gateway) | `POST/GET /v1/simulator/scenarios`, `GET/DELETE /v1/simulator/scenarios/{id}`, `GET /v1/simulator/scenarios/{id}/requests` |
| Inbound hook URL | `POST /hooks/{scenarioId}`, unauthenticated by design (the unguessable scenario id plus optional signature verification). |
| Owns data | `simulator` schema |
| Security | Never makes outbound requests. Bounded delays and request sizes. Scenarios and their requests expire after 24 h. |
| Tests | `tests/UnitTests/FailureSimulator`, `tests/IntegrationTests/Simulator` |

## Shared libraries (`src/BuildingBlocks`)

| Library | Contents |
|---|---|
| `RelayGrid.Contracts` | Versioned integration message records and the dispatch contract. No domain logic. |
| `RelayGrid.Messaging` | RabbitMQ connection management and topology (quorum queues, delivery limit, dead-letter queue), outbox relay with batched publisher confirms, inbox, consumers with per-consumer concurrency. |
| `RelayGrid.Observability` | OpenTelemetry setup (traces, metrics, logs; exported only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set), `ActivitySource` and `Meter` names, histogram buckets, correlation-id middleware. |
| `RelayGrid.Outbound` | SSRF-guarded `HttpClient` handler (checked at connect time), blocked address ranges, Standard Webhooks signer and verifier. |
| `RelayGrid.Security` | Internal identity tokens (ES256): the Gateway's issuer, the services' verifier, and `TenantIdentity`, which resolves the tenant on `/v1` routes. |

## Dashboard (`src/Web`)

React 19, TypeScript, Vite and TanStack Query. Built into the Gateway image and served from the Gateway's origin. It calls only the public API with an API key. Pages: landing and architecture pages, Overview, Events, Endpoints, Deliveries, Guided demo, Simulator, Jobs, Observability, Settings. Tests: Vitest and Testing Library (`npm test`). Design rules: [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md).
