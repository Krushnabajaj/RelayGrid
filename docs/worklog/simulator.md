# Worklog: Failure Simulator (APIForge)

**Date:** 2026-10-20 · **Branch:** `claude/failure-simulator-347056` · **Project:** `src/Services/FailureSimulator/RelayGrid.FailureSimulator`

A controlled webhook receiver. A tenant creates a *scenario* (a fixed behaviour), points a RelayGrid endpoint at its `hookUrl`, and the simulator answers each delivery as the scenario dictates. It records metadata about every request (never the body) and reports expected versus actual outcomes. It never makes outbound requests.

## 1. Design

### Data (schema `simulator`, role `rg_simulator`)
One migration: `20261019192108_InitialScenarios`.

| Table | Columns | Notes |
|---|---|---|
| `scenarios` | `id`, `tenant_id`, `name`, `mode`, `params` (jsonb), `signing_secret` (nullable), `verify_signature`, `created_at`, `expires_at`, `received_count` | `expires_at = created_at + 24 h`. Indexes `(tenant_id, created_at, id)` for paging and `(expires_at)` for cleanup. |
| `received_requests` | `id`, `scenario_id` (FK, cascade), `tenant_id`, `webhook_id`, `received_at`, `signature_valid` (nullable), `sequence` (nullable), `responded_status` (nullable), `responded_after_ms` (nullable), `body_bytes` | **No body column.** Index `(scenario_id, received_at, id)` for paging. |

Conventions copied from the Webhook Service: prefixed ids (`scn_…`, `rcv_…` + 32 hex of a UUIDv7), `DbTime` microsecond truncation, snake_case naming, migrations history in the service's own schema, `-- migrate` mode, `ConnectionStrings:Simulator` with the password falling back to `RG_SIMULATOR_DB_PASSWORD`, tenant query filters, manual validation that returns Problem Details, the dev tenant header filter, request body limits, `/health/live` and `/health/ready`, OpenAPI and Scalar in Development with telemetry, agent and MCP disabled.

`Program.cs` uses top-level statements and ends with the marker `public sealed partial class SimulatorEntryPoint;`. Tests host it with `WebApplicationFactory<SimulatorEntryPoint>`, matching `WebhookServiceEntryPoint` and `JobServiceEntryPoint`; with several services in one test project, `Program` would be ambiguous.

### Modes
All parameters are bounded and validated. Each mode accepts only the parameters it uses: an unknown or unused parameter is a 400 that names it (`params.delayMs`). Defaults are filled in, so the stored `params` is exactly what the scenario does.

| Mode | Parameters | Behaviour |
|---|---|---|
| `always_ok` | none | 200 |
| `always_fail` | `status` 400–599 (default 500), `retryAfterSeconds` | `status` |
| `fail_first_n` | `n` 1–20 (required), `status`, `retryAfterSeconds` | `status` for requests 1..n, then 200 |
| `flaky_percent` | `percent` 0–100 (required), `status`, `seed` (int64), `retryAfterSeconds` | fails with probability `percent`. With a seed the outcome is a fixed function of the request number (SplitMix64 over seed and sequence), so tests and demos are reproducible. 0 % and 100 % are deterministic without a seed. |
| `slow` | `delayMs` 0–30 000 (required) | waits, then 200 |
| `timeout` | `holdMs` 1–35 000 (default 35 000) | holds the request until `holdMs` elapses or the client disconnects. A client that waits it out gets 200. |
| `status_sequence` | `statuses`: 1–20 statuses from 200 to 599 (required), `retryAfterSeconds` | answers in order, then repeats the last status |

`retryAfterSeconds` (0–3600) adds `Retry-After` to failure responses (status ≥ 400) only.

**Race safety.** Each counted request takes its number with one atomic statement: `UPDATE simulator.scenarios SET received_count = received_count + 1 WHERE id = @id AND expires_at > @now RETURNING received_count`. The decision is then a pure function of `(mode, params, sequence)` (`ScenarioBehavior.Decide`). Thirty concurrent requests to `fail_first_n` with n=5 get exactly 5 failures, and their sequence numbers are exactly 1..30 (integration test).

### Hook endpoint `POST /hooks/{scenarioId}`
The endpoint takes no tenant header. The order of work is:
1. Look up the scenario by exact id, bypassing the tenant filter. An unknown, malformed or expired id gets 404.
2. Read the body, up to 512 KB; anything larger gets 413. The body is used only to verify the signature and to count its bytes.
3. If `verify_signature` is set, verify the Standard Webhooks signature. If it is invalid, missing, or the timestamp is more than 5 minutes off in either direction, record the request (`signature_valid=false`, status 401, no sequence number) and answer 401 with a Problem Details reason. **Rejected requests do not take a sequence number**, so forged traffic can't use up a `fail_first_n` budget.
4. Take the sequence number atomically, decide the response, and record the request.
5. For `slow` and `timeout` the record is first written as *pending* (`responded_after_ms` null). It is completed with the actual elapsed time. If the client disconnects, it becomes `no_response` (`responded_status` null). On host shutdown the hold ends early with 503.
6. Respond. The JSON body is `{ scenario, sequence, status }`, except for 204, 205 and 304, which get no body.

### Signature verification
The cryptography is the shared `RelayGrid.Outbound.StandardWebhooks` (from main), the same code the Job Service signs with. The simulator references `RelayGrid.Outbound` only for this; it never sends requests.
* `Security/HookSignature.cs` is a thin receiver-side wrapper. It names *why* a request fails (missing headers, non-numeric timestamp, more than 5 minutes old or in the future), so the 401 detail is useful. It then defers the match itself to `StandardWebhooks.Verify`: HMAC-SHA256 over `{id}.{timestamp}.{body}`, any of several space-separated signatures, constant-time comparison.
* Secrets are validated and generated with `StandardWebhooks.IsValidSecret` and `GenerateSecret`: `whsec_` + base64, at least 24 bytes.
* The published Standard Webhooks test vector is tested in `UnitTests/Outbound` (main) and again through the wrapper in `UnitTests/FailureSimulator/HookSignatureTests.cs`.
* History: the branch first had its own signer. It was replaced by the shared one when main gained `RelayGrid.Outbound`, so there is one implementation.

### Expected vs actual
`ScenarioSummary.Build` is pure and unit-tested. It counts finished requests by outcome: `"200"`, `"503"`, or `"no_response"`. Pending requests are counted separately. For each finished request it compares the outcome with `ScenarioBehavior.ExpectedOutcome(sequence)`. In `timeout` mode the expected outcome is `no_response`, so a client that waits 35 s is flagged as a mismatch. Unseeded `flaky_percent` has no expectation, so the expectation fields are `null`.

### Expiry
Expired scenarios are invisible immediately, because every query filters on `expires_at > now`. `ScenarioCleanupService` (a `BackgroundService`) deletes them from the database; their requests go with them through the cascade. The first sweep runs after `Simulator:Cleanup:InitialDelay` (1 min) and then every `Interval` (1 h). The service sleeps on a `PeriodicTimer` between sweeps and never polls. A failed sweep is logged and retried at the next tick.

### Signing secrets
* `verifySignature` defaults to true when a `signingSecret` is supplied.
* If `verifySignature: true` is sent without a secret, one is generated.
* A secret is returned **only in the creation response**, never by GET or list. It is stored in plaintext in `simulator.scenarios`, because it is a test receiver's verification key (see Limitations).
* There are at most 100 active scenarios per tenant (409 beyond that).

## 2. API

Management calls need `X-RelayGrid-Dev-Tenant: <uuid>` (the same filter as the Webhook Service; 401 without it). They are tenant-scoped: unknown, foreign and expired ids return 404.

| Method | Path | Result |
|---|---|---|
| POST | `/v1/simulator/scenarios` | 201 + `Location`; body has `id`, `hookUrl`, `expected`, `params`, `expiresAt`, and `signingSecret` (on creation only) |
| GET | `/v1/simulator/scenarios?limit=&cursor=` | newest first, keyset cursor on `(created_at, id)`, limit 1–100 (default 50) |
| GET | `/v1/simulator/scenarios/{id}` | the scenario |
| DELETE | `/v1/simulator/scenarios/{id}` | 204; its requests are deleted too and its hook answers 404 |
| GET | `/v1/simulator/scenarios/{id}/requests?limit=&cursor=` | `{ summary, data, nextCursor }`. `data` is newest first by `(received_at, id)`. `summary` covers *all* requests of the scenario: `expected` (one sentence), `received`, `rejectedSignatures`, `counted`, `pending`, `actualOutcomes`, `expectedOutcomes`, `mismatched`, `matchesExpected`, `nextExpectedOutcome`. |
| POST | `/hooks/{scenarioId}` | the receiver (no tenant header) |
| GET | `/health/live`, `/health/ready` | ready = PostgreSQL reachable |
| GET | `/scalar`, `/openapi/v1.json` | Development only |

`hookUrl` = `Simulator:PublicBaseUrl` + `/hooks/{id}` (Development: `http://localhost:5103`). If that is empty, the URL of the incoming request is used. Request walkthrough: `RelayGrid.FailureSimulator.http`.

## 3. Run and test

```bash
set -a; . ./.env; set +a
```
```bash
docker compose up -d
```
```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 dotnet run --project src/Services/FailureSimulator/RelayGrid.FailureSimulator -- migrate
```
```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 dotnet run --project src/Services/FailureSimulator/RelayGrid.FailureSimulator
```
The service listens on http://localhost:5103.

```bash
DOTNET_CLI_TELEMETRY_OPTOUT=1 dotnet test
```
To run only the simulator tests: `dotnet test --project tests/UnitTests --filter-namespace RelayGrid.UnitTests.FailureSimulator` and `dotnet test --project tests/IntegrationTests --filter-namespace RelayGrid.IntegrationTests.Simulator`.

## 4. Actual results (2026-10-20, this machine)

* `dotnet build --no-incremental`: **0 warnings, 0 errors**.
* After merging main (e5b3a3d…06a4155), `dotnet test` on the whole solution passed **395/395** (270 unit, 125 integration).
  * One earlier run had a single failure in main's `StatsApiTests.Overview_reflects_real_attempts_and_deliveries_for_the_tenant_only` (line 47, `DeliveriesByState["failed"]` 0 instead of 1). Its poll loop stops as soon as 3 attempts exist, so it can read before the second delivery's state lands. It is a race in that test, and this branch does not touch the Webhook Service. It passed on the rerun.
  * Before the merge: 340/340.
  * The simulator adds **98 unit tests**: signature wrapper (published vector, tampering, ±5-minute boundaries, multiple signatures, missing headers and bad timestamps), mode decisions (pinned seeded rolls), parameter validation, summary, and request validation.
  * It also adds **44 integration tests**. They cover every mode over HTTP; 30-way concurrent `fail_first_n`; signature rejection (tampered, unsigned, stale, future, wrong key) without using up failures; rotation headers; tenant isolation; expiry plus the cleanup sweep; delete; paging and the summary; 413 limits; health; schema ownership; and other roles denied.
* `-- migrate` against local Compose (Postgres on 55432) applied `20261019192108_InitialScenarios`.
* `scripts/database/verify-isolation.sh`: 28/28 passed afterwards.
* After the merge: `-- migrate` (no pending migrations) and the same curl smoke run on Kestrel gave identical results, including signed 503/503/200, 401 for a tampered body and for a stale timestamp, `no_response` in timeout mode, and 404/401/400 for the negative cases.
* Manual smoke run on Kestrel with curl, all as expected:
  * signed `fail_first_n` (n=2, Retry-After 3) answered 503, 503, then 200, with `Retry-After: 3` on the failures;
  * a tampered body got 401 "No v1 signature matches…"; a timestamp 10 minutes old got 401 "more than 5 minutes in the past";
  * the requests summary showed `received 5, rejectedSignatures 2, counted 3, matchesExpected true`;
  * in timeout mode, `curl -m 2` gave up (exit 28) and the request was recorded as `no_response` after 2004 ms;
  * slow 1500 ms answered 200 after 1.55 s;
  * another tenant got 404; no tenant header got 401; out-of-range `delayMs` got 400 naming `params.delayMs`;
  * delete returned 204, and the hook then answered 404;
  * `/scalar` returned 200 and `/openapi/v1.json` returned 200;
  * the hosted cleanup sweep logged "removed 0 expired scenarios" one minute after start.

### Shared-file edits (all additive)
* `RelayGrid.slnx`: one project line.
* `tests/UnitTests/RelayGrid.UnitTests.csproj` and `tests/IntegrationTests/RelayGrid.IntegrationTests.csproj`: one `ProjectReference` each.
* `tests/IntegrationTests/Infrastructure/DatabaseFixture.cs`: `.WithCommand("-c", "max_connections=200")` on the **test** container. After the merge, every in-memory host keeps its own pool. Main's tests plus the simulator's ran out of PostgreSQL's default 100 slots ("remaining connection slots are reserved for roles with the SUPERUSER attribute"). Main alone passed 81/81 twice and the simulator alone passed, but together they did not. The concurrent-bootstrap fix this branch originally made is dropped in favour of main's `_bootstrapGate`.
* `SimulatorFactory` is a **collection fixture** (`[Collection(SimulatorCollection.Name)]`), shared by the four simulator test classes. It takes `WebhookServiceFactory` (the assembly fixture) in its constructor for the shared container, and uses one private database via `DatabaseFixture.CreateDatabaseAsync`. Its pool is capped at 10 and pruned within seconds, and its admin helper connections are unpooled, so it barely uses the shared slots. `WebhookServiceFactory` was not changed.
* Tenant query filters are named (`SimulatorDbContext.TenantFilter`). The hook endpoint and cleanup bypass exactly that filter with `IgnoreQueryFilters([TenantFilter])`, as main's `TenantIsolationRulesTests` requires.
* There are no `Directory.Packages.props` or `docker-compose.yml` changes. `scripts/development/start-local.sh` (main) already starts the simulator on 5103 after `-- migrate`.

## 5. Limitations
* **Signing secrets are stored in plaintext** in `simulator.scenarios.signing_secret`, because the simulator must read them to verify. They are test-receiver keys, are returned only once, and expire with the scenario after 24 h. If real endpoint secrets were ever pasted in, AES-GCM encryption like the Webhook Service's planned `signing_secret_enc` would be the next step.
* The hook URL is protected only by the unguessable scenario id plus optional signature verification. The planned cloud protection (a shared-secret path segment, or network policy so that only the Job Service can reach it; SERVICE_CATALOG) is not built.
* The dev tenant header is the M1 stand-in for the Gateway's identity, as in the Webhook Service.
* The summary reads `(sequence, status, elapsed)` for every request of a scenario on each `/requests` call. That is fine for a 24-hour test receiver, but it is O(requests). A scenario that receives a very large volume would want SQL-side aggregation.
* A counted request whose insert fails after the sequence UPDATE leaves a gap in `received_count`. This is harmless: the summary counts rows, not the counter.
* A held request (`slow`/`timeout`) holds an HTTP connection but no database connection while it waits. The scenario cap (100 per tenant) does not limit concurrent held connections; Kestrel's limits do.
* There is no Compose service block for the simulator yet. It runs with `dotnet run`, like the Webhook Service.
* The shared tracking docs (CHANGELOG, TASK_BOARD, IMPLEMENTATION_STATUS, SESSION_HANDOFF, TEST_RESULTS, README, SERVICE_CATALOG) were intentionally **not** updated. The main session owns them.
