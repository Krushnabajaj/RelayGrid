# Known Limitations

What is incomplete, deliberately simplified, or constrained, as of **2026-10-20** (after RG-018). Each item names the milestone expected to address it, or says it is accepted.

## Functionality

| Limitation | Impact | Planned |
|---|---|---|
| The Failure Simulator, Gateway and web UI are on unmerged branches | E2E runs against a stub receiver; the API is called with the dev tenant header | Merge of parallel sessions |
| Lost `delivery.requested` messages are not yet re-emitted by a sweep (job creation is idempotent, so the sweep is safe to add) | A delivery could stay `pending` if a message were lost after publish confirm (very unlikely) | M3 |
| Graceful-shutdown drain is implemented but has no automated test | Unverified behaviour under SIGTERM | M3 |
| Per-endpoint concurrency limit (default 4) is enforced per claim: with W workers claiming at once an endpoint can briefly have W × limit attempts running. No circuit breaker yet | Short bursts above the limit under many workers | Accepted (approximation); circuit breaker post-MVP |
| The internal dispatch API uses a shared token, not per-service identity | A leaked token grants dispatch-spec access (incl. signing secrets) | Replace with Gateway identity tokens after merge |
| An idempotency key stays reserved for as long as its event is retained (not just 24 h as first drafted) | Stricter than many APIs; a key can't be reused for a new event | Accepted; revisit with retention (DATA_MODEL.md) |
| Payloads differing only in key order count as different requests for idempotency | A client that re-serialises with different key order gets 409 | Accepted, documented |
| No max endpoints per tenant, so one event could fan out to many deliveries | Large fan-out in one transaction | Quotas in M2 |
| No Gateway: the Webhook Service is called directly | No API keys or rate limits | M2 |
| PATCH cannot clear a field except `description` (send `""`); omitted fields are unchanged | Minor API ergonomics | Accepted for v1 |
| Concurrent PATCHes to the same endpoint are last-write-wins (no optimistic concurrency) | Rare lost update on simultaneous edits | Revisit when the dashboard edits endpoints (M5) |
| Subscriptions per endpoint are capped at 100 and returned without pagination | Use `*` for broad subscriptions | Accepted |
| Event types are free-form names; there is no event-type registry yet | No catalogue of types in the UI | M1/M5 |

## Security

| Limitation | Impact | Planned |
|---|---|---|
| **Development-only tenant header** `X-RelayGrid-Dev-Tenant` identifies the tenant. Startup refuses `DevAuth:Enabled` in Production | Anyone who can reach the service in Development can act as any tenant | Replaced by Gateway identity tokens in M2 |
| Endpoint URL checks inspect the URL only. A public hostname that resolves to a private IP passes registration | It would be blocked at connect time once the delivery client exists | Connect-time SSRF guard, M3 |
| `localhost` (and `simulator`) may use plain http in Development via `Endpoints:AllowInsecureHosts` | Development convenience only | Accepted; must stay empty in Production config |
| No Row-Level Security; isolation relies on EF Core query filters plus role-per-schema | A raw SQL query that forgets `tenant_id` would not be caught by the database | Post-MVP hardening |

## Operations

| Limitation | Impact | Planned |
|---|---|---|
| One PostgreSQL server is shared by all services | Shared failure domain and connection limit | Accepted (ADR-0003) |
| Logs are plain console output; no correlation ids or OpenTelemetry yet (attempt `traceId` fields are empty) | Harder cross-service debugging | RG-019, M4 |
| CI workflow written and its steps run locally, but **not yet run on GitHub** | CI status unverified | When the repository is pushed (needs licence decision Q4) |
| The project lives under OneDrive | Sync may interfere with `bin/obj`, `.git`, Docker mounts | Q5 |
