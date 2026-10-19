# Known Limitations

What is incomplete, deliberately simplified, or constrained, as of **2026-10-20**. Each item names the milestone expected to address it, or says it is accepted.

## Functionality

| Limitation | Impact | Planned |
|---|---|---|
| Only endpoints and subscriptions exist. No events, deliveries, worker, retries or simulator yet | Nothing is delivered yet | M1 (RG-011 → RG-018) |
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
| Logs are plain console output; no correlation ids or OpenTelemetry yet | Harder cross-service debugging | RG-019 (M1), M4 |
| CI workflow written and its steps run locally, but **not yet run on GitHub** | CI status unverified | When the repository is pushed (needs licence decision Q4) |
| The project lives under OneDrive | Sync may interfere with `bin/obj`, `.git`, Docker mounts | Q5 |
