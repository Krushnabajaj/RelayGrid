# Implementation Status

Last updated: **2026-10-20** (after merging the Gateway, Simulator and web branches and wiring them together).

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
| Gatekeeper | API keys (hashed), scopes, rotation with overlap, revocation across instances | FR-G01/02 | 🟩 | Gateway AuthTests (14 integration) and key unit tests; docs/worklog/gateway.md §7 |
| Gatekeeper | Tenant isolation end to end: API key → Gateway → signed ES256 identity → service query filters | FR-G03 | 🟩 | TenantIdentityTests, Another_tenant_gets_404_*, Gateway ProxyTests (forged headers stripped) |
| Gatekeeper | Redis token bucket + RateLimit headers (draft 11) + in-process fallback | FR-G04/05 | 🟩 | Gateway RateLimit tests (two instances share one bucket; Redis down → fallback) |
| Gatekeeper | Daily event quota, audit log | FR-G06/07 | 🟩 | Quota and audit integration tests |
| Gatekeeper | Sandbox tenants (24 h, Simulator-only destinations, per-IP creation limit, hourly purge) | FR-G09 | 🟩 | Sandbox integration tests (9); used by the guided demo |
| APIForge | Simulator scenarios (7 modes, race-safe sequence numbers, 24 h expiry) | FR-S01 | 🟩 | Simulator unit (98) and integration (44) tests; docs/worklog/simulator.md |
| APIForge | Signature verification at receiver, expected-vs-actual report | FR-S02 | 🟩 | HookSignatureTests; `The_failure_simulator_verifies_each_signed_retry…` (real Job Service → real Simulator) |
| APIForge | SSRF guard at connect time (DNS rebinding-safe), no redirects | FR-S05 | 🟩 | SsrfGuardTests, DeliveryPipelineTests (hostname → 10.0.0.5 blocked) |
| TracePilot | OTel traces across hops (API → outbox → RabbitMQ → job → delivery; retries linked) | FR-O01 | 🟩 | DeliveryPipelineTests `One_event_is_one_trace…`; seen in local Tempo 2026-10-20 |
| TracePilot | Metrics, logs, health; correlation ids; secrets kept out of logs | FR-O02–04 | 🟩 | ObservabilityTests, `Secrets_tokens_and_payloads_never_appear_in_logs` |
| TracePilot | Local Grafana stack (Compose profile `observability`) with a provisioned RelayGrid dashboard; Grafana phone-home and plugin downloads off | FR-O02 | 🟦 verified manually 2026-10-20 | Dashboard showed live rates; Prometheus series checked by query; no plugins installed |
| Perf | k6 ingestion + delivery baseline; four bottlenecks found and fixed | — | 🟦 measured 2026-10-20 | PERFORMANCE_RESULTS.md |
| Deploy | Container images for all four services (non-root, pinned; Gateway image includes the dashboard) + `app` Compose profile | — | 🟦 verified manually 2026-10-20 | DEPLOYMENT.md "Run the services as containers" |
| Web | Dashboard: overview, events, endpoints (secret shown once, rotate), deliveries with live attempt timeline, replay/cancel, jobs, workers, observability, Simulator, settings; API key session through the Gateway | FR-O05, FR-W14 | 🟩 | 79 Vitest tests; checked in the browser through the Gateway, including at 375 px |
| Web | Landing page + guided demo (sandbox → endpoint → scenario → event → live recovery) | — | 🟩 | Simulator.test.tsx; run in the browser against the local stack (3 attempts, 503/503/200, signatures valid) |
| Deploy | Public demo | — | ⬜ not planned: the owner requires that nothing leaves this PC | |

## MVP acceptance criteria (brief §13)

Checked 2026-10-20 against the code and the running local stack. 🟩 verified · 🟨 partly / with a stated gap · ⬜ not met · N/A.

**Core functionality**

| Criterion | Status | Evidence |
|---|---|---|
| A developer can register an endpoint | 🟩 | EndpointsApiTests; through the Gateway in the guided demo |
| A developer can submit an event | 🟩 | EventsApiTests; guided demo |
| The event is durably accepted before the API reports success | 🟩 | 202 only after commit (EventsApiTests); `Events_are_still_accepted_when_the_broker_is_unreachable…` |
| A background worker processes the delivery job | 🟩 | DeliveryPipelineTests; JobStoreTests |
| Delivery attempts and outcomes are recorded | 🟩 | DeliveriesApiTests; attempt timeline in the dashboard |
| A failed delivery is retried according to the configured policy | 🟩 | `A_webhook_that_fails_twice…`; JobStoreTests backoff; RetryAndClassificationTests |
| Retry exhaustion results in dead-letter handling | 🟩 | `Exhausted_retries_dead_letter…` |
| An authorized user can replay an eligible event | 🟩 | Replay in DeliveriesApiTests and the pipeline test; scope `deliveries:replay` enforced by the Gateway (EdgeRulesTests) |
| Duplicate submissions follow the documented idempotency semantics | 🟩 | EventsApiTests (replay, 409, concurrent duplicates) |
| API keys and tenant boundaries are enforced | 🟩 | Gateway AuthTests; TenantIdentityTests; Another_tenant_gets_404_* |
| Rate limiting works according to documented semantics | 🟩 | Gateway RateLimit tests (headers draft 11, shared bucket, fallback, daily quota) |
| The failure simulator can demonstrate a failed delivery and recovery | 🟩 | `The_failure_simulator_verifies_each_signed_retry…`; guided demo in the browser (503, 503, 200) |
| The dashboard displays real application state | 🟩 | Every screen reads the API through the Gateway; checked in the browser 2026-10-20 |
| Logs and traces help identify a failed event | 🟩 | Attempts carry a trace id; a 503 attempt's id opened a 33-span trace in Tempo spanning Gateway → services → Simulator; correlation ids in logs |
| The main workflow is covered by automated tests | 🟩 | DeliveryPipelineTests (12 scenarios, one against the real Simulator); 79 web tests |

**Reliability and security**

| Criterion | Status | Evidence |
|---|---|---|
| Worker restart behavior is tested | 🟩 | Drain tests; lease recovery and fencing (`A_worker_that_lost_its_lease…`) |
| Duplicate message handling is tested | 🟩 | Inbox duplicates (DeliveriesApiTests); `Creating_the_same_delivery_job_twice…`; burst exactly-once test |
| Retry behavior is tested | 🟩 | See above |
| Invalid signatures are rejected | 🟩 | Simulator HookSignatureTests and integration tests (tampered, stale, wrong key); forged identity tokens rejected (TenantIdentityTests) |
| Rate-limit exhaustion is tested | 🟩 | Gateway RateLimit tests (429 + Retry-After) |
| Cross-tenant access is rejected | 🟩 | 404 matrix in service tests; tokens carry the tenant |
| Dangerous outbound destinations are blocked | 🟩 | SsrfGuardTests; `A_hostname_that_resolves_to_a_private_address…`; sandbox Simulator-only rule |
| Secrets do not appear in logs or committed files | 🟩 | `Secrets_tokens_and_payloads_never_appear_in_logs`; Gateway log tests; scan of project files for the .env values found none (2026-10-20); `.env` is git-ignored |
| Health checks work | 🟩 | `/health/live`, `/health/ready` on all four services (start-local checks them) |
| Configuration and startup failures are understandable | 🟨 | One-line messages for missing connection strings, identity keys and Production misconfiguration (Gateway test for `ForwardDevTenantHeader`); not every setting is covered by a test |

**Deployment and showcase**

| Criterion | Status | Evidence |
|---|---|---|
| Local setup instructions work from a clean checkout | 🟨 | `init-env.sh` + `start-local.sh` run on this machine; not repeated from a fresh clone (the owner asked for no commits, so a clone would not contain the current work) |
| Docker Compose starts the required local dependencies | 🟩 | `docker compose up -d --wait`; plus the `app` and `observability` profiles |
| Database migrations can be applied reproducibly | 🟩 | Each service's `migrate` command (start-local and the `*-migrate` containers) |
| CI builds the project and runs the configured tests | 🟨 | Workflow written; its steps pass locally; never run on GitHub, because nothing is pushed by the owner's choice |
| The public demo, if deployed, is reachable within its documented limitations | N/A | Not deployed: the owner requires that nothing leaves this PC |
| A visitor can explore a controlled demonstration | 🟩 | Guided demo and sandbox tenants (local) |
| Architecture diagrams reflect the actual implementation | 🟩 | The dashboard's architecture page marks every component as built; ARCHITECTURE.md is the design reference |
| The repository explains how to run and test the project | 🟩 | README, DEPLOYMENT.md, TESTING_STRATEGY.md |
| Actual test and performance results are documented | 🟩 | TEST_RESULTS.md, PERFORMANCE_RESULTS.md |
| No paid infrastructure is enabled without approval | 🟩 | None used; everything runs locally |
