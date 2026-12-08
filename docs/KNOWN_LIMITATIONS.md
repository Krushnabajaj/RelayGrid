# Known Limitations

What is incomplete, deliberately simplified, or constrained, as of **2026-10-20** (after merging the Gateway, Simulator and dashboard). Each item names the milestone expected to address it, or says it is accepted.

## Functionality

| Limitation | Impact | Planned |
|---|---|---|
| Per-endpoint concurrency limit (default 4) is enforced per claim: with W workers claiming at once an endpoint can briefly have W × limit attempts running. No circuit breaker yet | Short bursts above the limit under many workers | Accepted (approximation); circuit breaker post-MVP |
| The same limit caps throughput to one endpoint at about limit ÷ attempt time (about 58/s against a 1 ms receiver; about 20/s against a 200 ms one) | A single very busy endpoint builds a backlog unless `Worker:MaxConcurrentPerEndpoint` is raised | Accepted, by design (PERFORMANCE_RESULTS.md); per-endpoint setting later |
| The internal dispatch API uses a shared token, not per-service identity | A leaked token grants dispatch-spec access (incl. signing secrets) | Replace with Gateway identity tokens after merge |
| An idempotency key stays reserved for as long as its event is retained (not just 24 h as first drafted) | Stricter than many APIs; a key can't be reused for a new event | Accepted; revisit with retention (DATA_MODEL.md) |
| Payloads differing only in key order count as different requests for idempotency | A client that re-serialises with different key order gets 409 | Accepted, documented |
| No max endpoints per tenant, so one event could fan out to many deliveries | Large fan-out in one transaction | Quotas in M2 |
| PATCH cannot clear a field except `description` (send `""`); omitted fields are unchanged | Minor API ergonomics | Accepted for v1 |
| Concurrent PATCHes to the same endpoint are last-write-wins (no optimistic concurrency) | Rare lost update on simultaneous edits | Revisit when the dashboard edits endpoints (M5) |
| Subscriptions per endpoint are capped at 100 and returned without pagination | Use `*` for broad subscriptions | Accepted |
| Event types are free-form names; there is no event-type registry yet | No catalogue of types in the UI | M1/M5 |

## Security

| Limitation | Impact | Planned |
|---|---|---|
| **Development-only tenant header** `X-RelayGrid-Dev-Tenant` is accepted when no identity token is sent and `DevAuth:Enabled` is true (Development settings of the three services; start-up refuses it in Production) | In Development, anyone who can reach a service port directly (localhost only) can act as any tenant | Accepted for local tooling; off in Production |
| The Simulator's hook URL `POST /hooks/{scenarioId}` is unauthenticated (the unguessable id plus optional signature verification) | A leaked hook URL lets someone feed a scenario requests | Network policy or a secret path segment before any public deployment |
| Sandbox data in other schemas (endpoints, events, scenarios) is not purged when a sandbox expires; only `policy` rows are | Expired sandbox data accumulates in local databases | Retention jobs or a `tenant.purged` event |
| The ADR-0009 browser session token (`sandbox_sessions`) is not built; the dashboard holds the API key in `sessionStorage` | A script in the page could read the key (no third-party scripts are loaded) | Accepted for the local demo |
| The identity-token verifier accepts one public key | Rotating the Gateway's signing key needs a restart of every service | Two-key rotation (the `kid` is already set) |
| Endpoint URL checks inspect the URL only. A public hostname that resolves to a private IP passes registration | Blocked at connect time by the SSRF guard (tested), but only discovered on the first attempt | Accepted |
| `localhost` (and `simulator`) may use plain http in Development via `Endpoints:AllowInsecureHosts` | Development convenience only | Accepted; must stay empty in Production config |
| No Row-Level Security; isolation relies on EF Core query filters plus role-per-schema | A raw SQL query that forgets `tenant_id` would not be caught by the database | Post-MVP hardening |

## Operations

| Limitation | Impact | Planned |
|---|---|---|
| One PostgreSQL server is shared by all services | Shared failure domain and connection limit | Accepted (ADR-0003) |
| Logs go to the console and, when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, to the local Grafana stack. Nothing is exported by default and there is no hosted backend | Telemetry is lost when the services restart without the observability profile | Accepted for local use; hosted backend with Q2 |
| Root spans for background work (outbox sweeps, connection opens) appear in Tempo next to request traces | Trace search shows some noise | Filter or sample in M4 polish |
| Performance measured on one laptop with Debug builds, one endpoint and an instant receiver | Numbers are a bottleneck-finding baseline, not capacity claims | More scenarios in PERFORMANCE_RESULTS.md "Not measured yet" |
| CI workflow written and its steps run locally, but **not yet run on GitHub** | CI status unverified | When the repository is pushed (needs licence decision Q4) |
| The project lives under OneDrive | Sync may interfere with `bin/obj`, `.git`, Docker mounts | Q5 |

## Dashboard

| Limitation | Impact | Planned |
|---|---|---|
| A sandbox allows 2 requests a second; the dashboard's live views poll (1.5–15 s) | Busy pages can hit 429; reads are retried after `Retry-After` | Accepted; not measured over long sessions |
| No axe-core or Playwright run; accessibility is covered by role/label tests and manual keyboard checks | Some issues may go unnoticed | Add when browsers can be installed for tests |
| Node.js 20.16 (end of life) on this machine, so the toolchain is pinned to Vite 6 and react-router 7 | Upgrades wait for Node 24 | RG-004 (owner machine) |
