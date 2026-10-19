# Implementation Status

Last updated: **2026-10-20** (after the performance baseline; main only, parallel branches not merged).

A feature is never marked 🟩 because it compiles. The "Evidence" column must name the test or result.

## Planning and design

| Item | Status | Evidence |
|---|---|---|
| Repository inspection | 🟩 done | Empty folder, no git, 2026-10-19 |
| Architecture proposal | 🟨 proposed, awaiting review | docs/ARCHITECTURE.md |
| ADR-0001…0010 | 🟨 proposed | docs/DECISIONS.md |
| Free-tier research | 🟦 recorded | docs/DEPLOYMENT_AND_COSTS.md (checked 2026-10-19) |
| Visual design directions | 🟩 owner chose A "Switchboard" (provisional), 2026-10-19 | docs/DECISIONS.md |
| Design system + logo assets | 🟦 written; contrast measured by script | docs/DESIGN_SYSTEM.md, docs/assets/brand/ |

## Product features

| Module | Feature | Req | Status | Evidence |
|---|---|---|---|---|
| Infra | Docker Compose: PostgreSQL, RabbitMQ, Redis (healthy, localhost-only ports) | — | 🟩 | TEST_RESULTS.md 2026-10-19 |
| Infra | Schema + role per service, enforced by PostgreSQL (ADR-0003) | — | 🟩 | `verify-isolation.sh` 28/28, 2026-10-19 |
| Infra | `.env` generation, SDK pin | — | 🟩 | TEST_RESULTS.md 2026-10-19 |
| Infra | Messaging: outbox relay (SKIP LOCKED, woken on commit), idempotent inbox consumers, quorum queues + dead-letter queue | ADR-0005 | 🟩 | OutboxRelayTests, EventPublishingTests, DeliveriesApiTests (duplicates) |
| Infra | One-command local stack (`scripts/development/start-local.sh`) | — | 🟦 verified manually 2026-10-20 | live check: delivery succeeded ~150 ms after acceptance |
| Infra | CI build + test workflow | — | 🟦 written; steps pass locally; not run on GitHub (no remote, by owner choice) | .github/workflows/ci.yml |
| HookRelay | Endpoints & subscriptions API (CRUD, soft delete, keyset paging) | FR-W01/02 | 🟩 | 24 integration + 96 unit tests, TEST_RESULTS.md 2026-10-20 |
| HookRelay | Registration-time URL checks (https, no userinfo, private/reserved IPs, ports) | FR-S05 (partial) | 🟩 | EndpointUrlPolicyTests, BlockedAddressRangesTests |
| Gatekeeper | Request size limit (16 KB management API) and validation Problem Details | FR-G08 | 🟩 | Oversized_* and Invalid_input_* tests |
| TracePilot | Liveness/readiness endpoints (Webhook Service) | FR-O04 (partial) | 🟩 | Health_endpoints_report_healthy |
| HookRelay | Durable event acceptance + idempotency (event + deliveries + outbox in one transaction; replay, 409, concurrent duplicates; 503 when DB is down) | FR-W03/04 | 🟩 | EventsApiTests (14), DatabaseOutageTests, DeliveryLifecycleTests, TEST_RESULTS.md 2026-10-20 |
| HookRelay | Delivery state machine (transitions enforced; event status derived; driven by attempt results) | FR-W13 | 🟩 | DeliveryLifecycleTests, DeliveriesApiTests, DeliveryPipelineTests |
| HookRelay | Event list/detail API | FR-W14 (partial) | 🟩 | EventsApiTests |
| Dev experience | Local API explorer (/scalar, Development only, no outbound requests) and narrated demo tour | — | 🟦 verified manually 2026-10-20 | Browser network log: only localhost:5101 |
| HookRelay | Delivery + attempt recording (per-endpoint timeout, attempt history with status, duration, error, snippet) | FR-W05/06 | 🟩 | DeliveryPipelineTests, DeliveriesApiTests |
| HookRelay | Retry with exponential backoff + full jitter, Retry-After, standard/demo-fast policies | FR-W07/08 | 🟩 | RetryAndClassificationTests, JobStoreTests, DeliveryPipelineTests |
| HookRelay | Dead-letter after exhaustion; non-retryable → failed | FR-W09 | 🟩 | JobStoreTests, DeliveryPipelineTests |
| HookRelay | Replay (new generation), cancel (queued and running jobs) | FR-W10/11 | 🟩 | DeliveriesApiTests, JobStoreTests, DeliveryPipelineTests |
| HookRelay | Standard Webhooks signing; encrypted secrets; rotation with overlap | FR-W12 | 🟩 | StandardWebhooksTests (published vector), DeliveriesApiTests, DeliveryPipelineTests (receiver verifies) |
| TaskForge | Durable job store, idempotent creation, SKIP LOCKED claiming | FR-J01/02 | 🟩 | JobStoreTests (6 workers × 300 jobs, each once) |
| TaskForge | Leases, fencing tokens, lease recovery | FR-J03 | 🟩 | JobStoreTests (zombie worker cannot overwrite) |
| TaskForge | Heartbeats + workers API; graceful drain on shutdown | FR-J04/05 | 🟩 | DeliveryPipelineTests (healthy worker; `Shutdown_lets_an_in_flight_attempt_finish…`, `Shutdown_cancels_attempts_that_outlive_the_drain…`) |
| TaskForge | Per-endpoint concurrency limit (default 4) in claiming | — | 🟩 | JobStoreTests `One_endpoint_cannot_take_more_than_its_share…`; ceiling measured in PERFORMANCE_RESULTS.md run 5 |
| HookRelay | Lost-message sweep: deliveries stuck in `pending` are re-requested | — | 🟩 | PendingSweepTests |
| HookRelay | Stats for the dashboard (`/v1/stats/overview`, `/v1/stats/queue`, `/v1/event-types`) | FR-O05 (API) | 🟩 | StatsApiTests, EventTypesApiTests, DeliveryPipelineTests |
| TaskForge | Event-driven dispatch, sleeps until next run_at or lease expiry | FR-J08 | 🟦 implemented; idle-query test exists for the outbox relay only | OutboxRelayTests |
| Gatekeeper | API keys (hashed), rotation, revocation | FR-G01/02 | 🟨 parallel session `gateway-m2` | |
| Gatekeeper | Tenant isolation | FR-G03 | 🟨 data layer done (query filters, 404 on foreign ids, tested); tenant still comes from a dev-only header until M2 | Another_tenant_gets_404_* |
| Gatekeeper | Redis token bucket + headers | FR-G04/05 | ⬜ | |
| Gatekeeper | Quotas, audit log | FR-G06/07 | ⬜ | |
| Gatekeeper | Sandbox tenants | FR-G09 | ⬜ blocked on Q3 | |
| APIForge | Simulator scenarios | FR-S01 | 🟨 parallel session `failure-simulator` | |
| APIForge | Signature verification at receiver | FR-S02 | ⬜ | |
| APIForge | SSRF guard at connect time (DNS rebinding-safe), no redirects | FR-S05 | 🟩 | SsrfGuardTests, DeliveryPipelineTests (hostname → 10.0.0.5 blocked) |
| TracePilot | OTel traces across hops (API → outbox → RabbitMQ → job → delivery; retries linked) | FR-O01 | 🟩 | DeliveryPipelineTests `One_event_is_one_trace…`; seen in local Tempo 2026-10-20 |
| TracePilot | Metrics, logs, health; correlation ids; secrets kept out of logs | FR-O02–04 | 🟩 | ObservabilityTests, `Secrets_tokens_and_payloads_never_appear_in_logs` |
| TracePilot | Local Grafana stack (Compose profile `observability`) with a provisioned RelayGrid dashboard; Grafana phone-home and plugin downloads off | FR-O02 | 🟦 verified manually 2026-10-20 | Dashboard showed live rates; Prometheus series checked by query; no plugins installed |
| Perf | k6 ingestion + delivery baseline; four bottlenecks found and fixed | — | 🟦 measured 2026-10-20 | PERFORMANCE_RESULTS.md |
| Deploy | Service container images (non-root, pinned) + `app` Compose profile | — | 🟦 verified manually 2026-10-20 | Migrations exit 0, both healthy, event delivered, one 26-span trace in Tempo (DEPLOYMENT.md) |
| Web | Dashboard screens | FR-O05, FR-W14 | ⬜ (design unblocked) | |
| Web | Landing page + guided demo | — | ⬜ (design unblocked) | |
| Deploy | Public demo | — | ⬜ blocked on Q2 | |

## MVP acceptance criteria (brief §13)

All ⬜ as of 2026-10-19. This table will mirror the brief's list once M1 starts, with evidence per row.
