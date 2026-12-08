# Known limitations

What is incomplete, deliberately simplified or constrained in the current code. Each item says what it affects and, where one is obvious, a possible next step.

## Functionality

| Limitation | Impact | Possible next step |
|---|---|---|
| The per-endpoint concurrency limit (default 4) is enforced per claim: with W workers claiming at once an endpoint can briefly have W × limit attempts running. There is no circuit breaker | Short bursts above the limit under many workers | A circuit breaker per endpoint |
| The same limit caps throughput to one endpoint at about limit ÷ attempt time (about 58/s against a 1 ms receiver, about 20/s against a 200 ms one) | A single very busy endpoint builds a backlog unless `Worker:MaxConcurrentPerEndpoint` is raised ([PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md)) | A per-endpoint setting |
| No retention jobs for events, deliveries, attempts, jobs, outbox or inbox rows | Tables grow without bound | Scheduled batch deletes per schema |
| An idempotency key stays reserved for as long as its event is kept | A key can't be reused for a new event | Expire keys with retention |
| Payloads differing only in key order count as different requests for idempotency | A client that re-serialises with a different key order gets 409 | None planned; documented behaviour |
| No limit on endpoints per tenant, so one event can fan out to many deliveries | Large fan-out in one transaction | A per-tenant endpoint limit in the tenant policy |
| PATCH cannot clear a field except `description` (send `""`); omitted fields are unchanged | Minor API ergonomics | None planned |
| Concurrent PATCHes to the same endpoint are last-write-wins | A rare lost update on simultaneous edits | Optimistic concurrency with ETags |
| Subscriptions per endpoint are capped at 100 and returned without pagination | Use `*` for broad subscriptions | None planned |
| Event types are derived from a tenant's events and subscriptions; there is no registry with descriptions or schemas | No catalogue of types beyond names and counts | An event-type registry |
| There is no job-level cancel endpoint; jobs are cancelled by cancelling their delivery | Cancelling from the Jobs page is not possible | Remove the Gateway route or add the endpoint |
| An endpoint that answers 410 is not disabled automatically | Its deliveries keep failing one attempt at a time | Auto-disable on 410 |

## Security

| Limitation | Impact | Possible next step |
|---|---|---|
| The **development-only tenant header** `X-RelayGrid-Dev-Tenant` is accepted when no identity token is sent and `DevAuth:Enabled` is true (Development settings of the three services; start-up refuses it in Production) | In Development, anyone who can reach a service port directly (localhost only) can act as any tenant | None; it is off in Production |
| The Simulator's hook URL `POST /hooks/{scenarioId}` is unauthenticated (the unguessable id plus optional signature verification) | A leaked hook URL lets someone feed a scenario requests | A network policy or a secret path segment for any public deployment |
| Sandbox data in other schemas (endpoints, events, scenarios) is not purged when a sandbox expires; only `policy` rows are | Expired sandbox data accumulates | Retention jobs or a `tenant.purged` event |
| The browser session token from ADR-0009 is not built; the dashboard holds the API key in `sessionStorage` | A script in the page could read the key (no third-party scripts are loaded) | Short-lived session tokens |
| The internal dispatch API uses a shared token, not per-service identity | A leaked token grants dispatch-spec access, including signing secrets | Signed service identity tokens for internal calls |
| The identity-token verifier accepts one public key | Rotating the Gateway's signing key needs a restart of every service | Two-key rotation (the `kid` is already set) |
| Endpoint URL checks at registration inspect the URL only. A public hostname that resolves to a private IP passes registration | Blocked at connect time by the SSRF guard (tested), but only discovered on the first attempt | None needed |
| `localhost` and `simulator` may use plain http in Development through `Endpoints:AllowInsecureHosts` | Development convenience only | Keep it empty in Production configuration |
| No Row-Level Security; isolation relies on EF Core query filters plus a role per schema | A raw SQL query that forgets `tenant_id` would not be caught by the database | PostgreSQL RLS with `SET LOCAL app.tenant_id` |

## Operations

| Limitation | Impact | Possible next step |
|---|---|---|
| One PostgreSQL server is shared by all services | Shared failure domain and connection limit | Accepted at this scale ([ADR-0003](adr/ADR-0003-schema-per-service.md)) |
| Telemetry is exported only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; locally that is the Grafana container | Telemetry is lost when the services run without the observability profile | Point OTLP at a hosted backend |
| Root spans for background work (outbox sweeps, connection opens) appear in Tempo next to request traces | Trace search shows some noise | Filter or sample them |
| Performance was measured on one laptop with Debug builds, one endpoint and an instant receiver | The numbers find bottlenecks; they are not capacity claims | More scenarios ([PERFORMANCE_RESULTS.md](PERFORMANCE_RESULTS.md)) |
| No production configuration or infrastructure-as-code | Hosting needs its own setup ([DEPLOYMENT.md](DEPLOYMENT.md)) | Add one when a hosting target is chosen |

## Dashboard

| Limitation | Impact | Possible next step |
|---|---|---|
| A sandbox allows 2 requests a second; the dashboard's live views poll (1.5 to 15 s) | Busy pages can hit 429; reads are retried after `Retry-After` | Not measured over long sessions |
| No axe-core or Playwright run; accessibility is covered by role and label tests and manual keyboard checks | Some issues may go unnoticed | Browser-based accessibility tests in CI |
| No command palette | Jumping to an id needs the list pages or a URL | A palette for ids |
