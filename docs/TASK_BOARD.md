# Task Board

Priorities: **P0** blocks the next milestone · **P1** needed for the milestone · **P2** nice to have.
Statuses: Todo · In progress · Blocked · Done (verified).

## M0 Foundations

| ID | Task | Pri | Depends on | Status | Acceptance criteria | Tests | Docs |
|---|---|---|---|---|---|---|---|
| RG-001 | Inspect repository; write architecture, ADRs, tracking docs | P0 | — | Done | Docs exist; all claims marked proposed | n/a | all of `docs/` |
| RG-002 | Three visual directions as HTML preview | P0 | — | Done | A, B, C with palettes, logo, hero, dashboard, delivery history, light/dark, mobile | n/a | design/design-directions.html |
| RG-003 | Owner decisions Q1–Q5 | P0 | RG-001, RG-002 | **Q1 answered (Switchboard, provisional); Q2–Q5 open** | Answers recorded in DECISIONS.md; ADRs moved to Accepted or revised | n/a | DECISIONS.md |
| RG-004 | Upgrade Node.js to 24 LTS; install k6 and GitHub CLI | P0 | — | Todo (owner machine) | `node -v` ≥ 24 | n/a | SESSION_HANDOFF |
| RG-005 | `global.json` (SDK 10.0.402, latestPatch), `.env.example`, `scripts/setup/init-env.sh` | P0 | — | Done | `dotnet --version` in repo → 10.0.402; generated `.env` has no `change-me` values and is git-ignored | manual, 2026-10-19 | DEPLOYMENT.md |
| RG-006 | Compose: PostgreSQL 18, RabbitMQ 4.x (management), Redis; healthchecks; role/schema bootstrap script | P0 | RG-005 | Done | `docker compose up` → all healthy; `scripts/database/verify-isolation.sh` passes | verify-isolation.sh | DEPLOYMENT.md (local) |
| RG-007 | CI workflow: build + unit tests on push/PR | P1 | RG-010 | In progress: workflow written, steps pass locally; awaiting first GitHub run | Green run on GitHub | CI | TESTING_STRATEGY |
| RG-008 | Design system doc from chosen direction | P1 | Q1 | Done | Tokens with measured contrast, type scale, components, logo assets | contrast script | DESIGN_SYSTEM.md |
| RG-009 | ~~Outline wordmark text to SVG paths~~ | P2 | — | **Obsolete (2026-10-20)** | Relay Path wordmark SVGs removed; the owner's raster logo replaced them (DESIGN_SYSTEM.md §9, commit c671ec5) | n/a | DESIGN_SYSTEM.md |

## M1 Vertical slice

| ID | Task | Pri | Depends on | Status | Acceptance criteria | Tests |
|---|---|---|---|---|---|---|
| RG-010 | Solution file (`RelayGrid.slnx`), `Directory.Build.props` (net10.0, nullable, warnings as errors), `Directory.Packages.props`; then Webhook Service endpoints + subscriptions API (dev-only tenant header, removed in M2) | P0 | RG-006 | Done (2026-10-20, 120 tests) | `dotnet build` green with warnings as errors; CRUD works; validation errors are Problem Details | API integration |
| RG-011 | Event acceptance: transaction (event + deliveries + outbox), `Idempotency-Key` | P0 | RG-010 | Done (2026-10-20, 174 tests; plus local API explorer and demo tour) | 202 only after commit; duplicate key → same response; different body → 409 | Testcontainers PG |
| RG-012 | Outbox relay with publisher confirms; `RelayGrid.Contracts` v1 messages | P0 | RG-011 | Done (68612ee) | Messages arrive; crash-between-publish-and-mark yields duplicate, not loss | Testcontainers PG+MQ |
| RG-013 | Job Service: consume `delivery.requested` → idempotent job insert + inbox | P0 | RG-012 | Done (e984e93) | Duplicate message → 1 job | Testcontainers |
| RG-014 | Dispatcher: `SKIP LOCKED` claim, lease token, execute, record execution | P0 | RG-013 | Done (e984e93; 6 workers × 300 jobs test) | 2 workers × 1,000 jobs → each attempt once | Concurrency test |
| RG-015 | `webhook.deliver` handler: dispatch spec API, HTTP POST with timeouts, outcome classification | P0 | RG-014 | Done (e5b3a3d, e984e93; signed + SSRF-guarded) | Classification table covered | Unit + integration |
| RG-016 | Backoff with full jitter + `Retry-After`; dead-letter; `attempt-completed` → Webhook Service updates delivery | P0 | RG-015 | Done (e984e93) | State machine transitions verified; out-of-order results ignored for state | Unit + integration |
| RG-017 | Simulator basic: `always_ok`, `status`, `fail_first_n`, `slow` | P0 | RG-006 | Done (merged 2026-10-20; 7 modes, signature verification, expected-vs-actual report) | Scenario responds as configured | API integration |
| RG-018 | E2E: fail 3× then succeed; exhaust → dead-letter | P0 | RG-016, RG-017 | Done (12 pipeline scenarios; one against the real Simulator on a socket, verifying signatures) | Both scenarios pass | E2E |
| RG-019 | Structured logging + correlation id + health endpoints (all services) | P1 | RG-010 | Done (dea104b; OpenTelemetry, correlation ids, log-hygiene test) | Correlation id visible across services in logs | Integration |
| RG-020 | Docs: API_CONTRACTS, TROUBLESHOOTING, KNOWN_LIMITATIONS, TEST_RESULTS | P1 | RG-018 | Mostly done: TROUBLESHOOTING, KNOWN_LIMITATIONS, TEST_RESULTS current; no separate API_CONTRACTS (each service's `/openapi/v1.json` and SERVICE_CATALOG are the contract) | Reflect actual implementation | n/a |

## Later milestones (to be broken down when M1 is done)

| ID | Task | Milestone |
|---|---|---|
| RG-030 | Gateway + Policy module, API keys, internal identity tokens | M2: done (merged 2026-10-20; services verify the token) |
| RG-031 | Redis token bucket + headers + fallback | M2: done |
| RG-032 | Tenant isolation matrix tests | M2: done (Gateway scope matrix; 404 tests per service; TenantIdentityTests) |
| RG-033 | Sandbox tenants (if ADR-0009 approved) | M2: done (accepted under owner delegation) |
| RG-040 | Leases/fencing recovery, heartbeats, graceful shutdown | M3: done (fencing + recovery in RG-014; drain tests b53ddde) |
| RG-041 | Adaptive dispatch + idle query test | M3: dispatch done; the idle-query test covers the outbox relay only |
| RG-042 | Standard Webhooks signing + simulator verification | M3: signing done; simulator verification after merge |
| RG-043 | SSRF-guarded HttpClient + matrix tests | M3: done (SsrfGuardTests, pipeline test) |
| RG-044 | Replay, cancel, poison-message DLQ | M3: done (DeliveriesApiTests, pipeline tests) |
| RG-050 | OpenTelemetry across services + local LGTM + dashboards | M4: done (profile `observability`, provisioned dashboard; verified manually 2026-10-20) |
| RG-060 | React app scaffold in approved design | M5: done (dashboard through the Gateway, Simulator pages; 79 tests) |
| RG-070 | Landing page + guided demo | M6: done (`/app/demo`, verified in the browser on host and containers) |
| RG-080 | Deployment per Q2 + cost doc update | M7: container images + `app` profile written (local); public deployment blocked on Q2 |
| RG-081 | k6 performance runs | M7: baseline done (PERFORMANCE_RESULTS.md; 4 bottlenecks fixed); more scenarios open |
