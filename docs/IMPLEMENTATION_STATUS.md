# Implementation Status

Last updated: **2026-10-20**. Legend: ⬜ not started · 🟨 in progress · 🟦 implemented (builds) · 🟩 tested (named tests pass) · 🚀 deployed · ⭐ demonstrated in live demo.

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
| Infra | CI build + test workflow | — | 🟦 written; steps pass locally, not yet run on GitHub | .github/workflows/ci.yml |
| HookRelay | Endpoints & subscriptions API (CRUD, soft delete, keyset paging) | FR-W01/02 | 🟩 | 24 integration + 96 unit tests, TEST_RESULTS.md 2026-10-20 |
| HookRelay | Registration-time URL checks (https, no userinfo, private/reserved IPs, ports) | FR-S05 (partial) | 🟩 | EndpointUrlPolicyTests, BlockedAddressRangesTests |
| Gatekeeper | Request size limit (16 KB management API) and validation Problem Details | FR-G08 | 🟩 | Oversized_* and Invalid_input_* tests |
| TracePilot | Liveness/readiness endpoints (Webhook Service) | FR-O04 (partial) | 🟩 | Health_endpoints_report_healthy |
| HookRelay | Durable event acceptance + idempotency (event + deliveries + outbox in one transaction; replay, 409, concurrent duplicates; 503 when DB is down) | FR-W03/04 | 🟩 | EventsApiTests (14), DatabaseOutageTests, DeliveryLifecycleTests, TEST_RESULTS.md 2026-10-20 |
| HookRelay | Delivery state machine (transitions enforced; event status derived) | FR-W13 | 🟩 domain only; nothing drives transitions until RG-016 | DeliveryLifecycleTests (all 36 state pairs checked) |
| HookRelay | Event list/detail API | FR-W14 (partial) | 🟩 | EventsApiTests |
| Dev experience | Local API explorer (/scalar, Development only, no outbound requests) and narrated demo tour | — | 🟦 verified manually 2026-10-20 | Browser network log: only localhost:5101 |
| HookRelay | Delivery + attempt recording | FR-W05/06 | ⬜ | |
| HookRelay | Retry with backoff + jitter | FR-W07/08 | ⬜ | |
| HookRelay | Dead-letter / failed states | FR-W09 | ⬜ | |
| HookRelay | Replay, cancel | FR-W10/11 | ⬜ | |
| HookRelay | Standard Webhooks signing | FR-W12 | ⬜ | |
| TaskForge | Job store, SKIP LOCKED claiming | FR-J01/02 | ⬜ | |
| TaskForge | Leases, fencing, recovery | FR-J03 | ⬜ | |
| TaskForge | Heartbeats, graceful shutdown | FR-J04/05 | ⬜ | |
| TaskForge | Adaptive dispatch (idle = no polling) | FR-J08 | ⬜ | |
| Gatekeeper | API keys (hashed), rotation, revocation | FR-G01/02 | ⬜ | |
| Gatekeeper | Tenant isolation | FR-G03 | 🟨 data layer done (query filters, 404 on foreign ids, tested); tenant still comes from a dev-only header until M2 | Another_tenant_gets_404_* |
| Gatekeeper | Redis token bucket + headers | FR-G04/05 | ⬜ | |
| Gatekeeper | Quotas, audit log | FR-G06/07 | ⬜ | |
| Gatekeeper | Sandbox tenants | FR-G09 | ⬜ blocked on Q3 | |
| APIForge | Simulator scenarios | FR-S01 | ⬜ | |
| APIForge | Signature verification at receiver | FR-S02 | ⬜ | |
| APIForge | SSRF guard | FR-S05 | ⬜ | |
| TracePilot | OTel traces across hops | FR-O01 | ⬜ | |
| TracePilot | Metrics, logs, health | FR-O02–04 | ⬜ | |
| Web | Dashboard screens | FR-O05, FR-W14 | ⬜ (design unblocked) | |
| Web | Landing page + guided demo | — | ⬜ (design unblocked) | |
| Deploy | Public demo | — | ⬜ blocked on Q2 | |

## MVP acceptance criteria (brief §13)

All ⬜ as of 2026-10-19. This table will mirror the brief's list once M1 starts, with evidence per row.
