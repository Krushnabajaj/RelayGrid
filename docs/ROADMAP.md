# Roadmap

> Proposed plan (2026-10-19), assuming about 15–20 focused hours per week. Dates are targets, not commitments. Each milestone ends with the end-of-session protocol (docs, changelog, handoff, tests recorded).

| Milestone | Target window | Goal | Exit criteria (all verified) |
|---|---|---|---|
| **M0 Foundations** | Week 1 (Oct 20–26) | Approved architecture and design direction; solution skeleton; Compose infrastructure; CI skeleton | Owner approved Q1–Q3; `docker compose up` starts PostgreSQL, RabbitMQ, Redis healthy; `dotnet build` green in CI |
| **M1 Vertical slice** | Weeks 2–3 | Endpoint → event → delivery → worker → simulator → attempt recorded; retry with backoff; dead-letter | E2E test: simulator fails 3 times then succeeds → delivery `Succeeded` with 4 attempts; Testcontainers tests for idempotent acceptance, outbox, inbox, `SKIP LOCKED` claim |
| **M2 Gatekeeper** | Week 4 | API keys, tenant isolation, internal identity, Redis token bucket, audit log, sandbox tenants | Cross-tenant matrix passes; 429 with headers under k6; key never in logs |
| **M3 Reliability** | Weeks 5–6 | Leases + fencing, recovery sweep, graceful shutdown, heartbeats, replay, cancellation, poison messages, Standard Webhooks signing, SSRF guard, adaptive scheduling | Reliability suite passes (worker kill, broker pause, DB outage, duplicates); SSRF matrix passes; signature vectors pass |
| **M4 Observability** | Week 7 | OTel across all hops, metrics, dashboards JSON, health endpoints | One event yields a connected trace across 4 services (asserted via Tempo API); dashboards render from real data |
| **M5 Dashboard** | Weeks 8–9 | React app in approved design: Overview, Events, Endpoints, Deliveries (timeline), Jobs, Policies, Simulator, Observability, Settings | Every screen backed by real API; loading/empty/error states; Playwright smoke + axe checks pass; mobile without horizontal overflow |
| **M6 Landing + demo** | Week 10 | Landing page, interactive guided demo using a sandbox tenant | Visitor can run fail-retry-succeed demo end to end locally |
| **M7 Deploy + measure** | Week 11 | Free-tier deployment (per Q2), CD workflow, k6 runs | Public URL reachable within documented limits; DEPLOYMENT_AND_COSTS updated with real usage; PERFORMANCE_RESULTS recorded |
| **M8 Hardening + buffer** | Week 12 | Security review, docs pass, demo script/video, fix backlog | All MVP acceptance criteria checked in IMPLEMENTATION_STATUS |

## Deferred beyond the MVP (to protect the schedule)

* Owner accounts / OIDC sign-in, teams, RBAC.
* PostgreSQL Row-Level Security.
* Per-endpoint circuit breaker and concurrency limits (jitter + global worker cap only in MVP).
* Ordered delivery per endpoint.
* Auto-disable endpoints on repeated 410 / long failure.
* Event payload schema validation (JSON Schema per event type).
* Payload transformations, filtering expressions, fan-in.
* Asymmetric (`v1a`) webhook signatures.
* Extracting the Policy module into its own service.
* Additional job types beyond `webhook.deliver` (the engine stays generic, but only one handler ships).
* Multi-region, Kubernetes, Kafka.
