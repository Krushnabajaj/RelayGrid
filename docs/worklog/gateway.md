# Worklog: Gateway (Gatekeeper) and Policy module, milestone M2

* **Branch:** `claude/gateway-m2-0f5da0` (based on `68612ee`, RG-012; `main` merged in locally at `06a4155` to test against the Webhook and Job Services, see §10)
* **Date:** 2026-10-20
* **Scope:** the Gateway (`src/Gateway/RelayGrid.Gateway`, port 5100), the Policy module library (`src/Services/PolicyService/RelayGrid.Policy`, schema `policy`), and a new shared library for internal identity tokens (`src/BuildingBlocks/RelayGrid.Security`).

> **Owner decision recorded here.** The owner has told us to build the whole project. For this work, **ADR-0002, ADR-0007, ADR-0008 and ADR-0009 are treated as accepted**, including the ADR-0009 security assumption (sandbox tenants limited to the Simulator). The ADR files still say *Proposed*: this branch doesn't edit shared docs, so the main session should flip their status when it merges.

## 1. What exists now

| Piece | Where | What it does |
|---|---|---|
| Gateway | `src/Gateway/RelayGrid.Gateway` | Public entry point. API-key authentication, scopes, Redis token-bucket rate limits with an in-process fallback, daily event quota, body limits, correlation ids, the sandbox SSRF rule, YARP forwarding with an ES256 identity token. Hosts the Policy module in-process. |
| Policy module | `src/Services/PolicyService/RelayGrid.Policy` | Own `PolicyDbContext` (schema `policy`, role `rg_policy`). Tenants, API keys, tenant policies, audit log, sandbox sessions. Key verification with a 30 s cache, key lifecycle, sandbox bootstrap, hourly cleanup. |
| Security library | `src/BuildingBlocks/RelayGrid.Security` | `InternalIdentityIssuer` (Gateway), `InternalIdentityVerifier` + `RequireInternalIdentity()` endpoint filter (services). |
| Migration | `20261019193239_InitialPolicySchema` | Applied to local Compose (see §6). |
| Tests | `tests/UnitTests/Gateway` (98), `tests/IntegrationTests/Gateway` (45) | See §7. |
| Request walkthrough | `src/Gateway/RelayGrid.Gateway/RelayGrid.Gateway.http` | Sandbox → endpoint → event → scopes → rotate → revoke → audit. |

Gateway-owned routes:

| Route | Scope | Notes |
|---|---|---|
| `POST /v1/sandbox` | none | Sandbox tenant (24 h), default sandbox policy, first key with every scope. 5 per hour per client address. |
| `POST /v1/api-keys` | `keys:manage` | Returns the secret once. `scopes` must be a subset of the caller's own scopes. |
| `GET /v1/api-keys` | `keys:manage` | Prefixes and status (`active`, `rotating`, `expired`, `revoked`), never secrets. |
| `POST /v1/api-keys/{id}:rotate` | `keys:manage` | New key with the same name and scopes; the old key expires after 24 h (`Policy:KeyRotationOverlap`). Rotating a key that was already rotated returns 409. |
| `DELETE /v1/api-keys/{id}` | `keys:manage` | Revokes immediately; idempotent; 204. |
| `GET /v1/policy` | `policies:read` | Tenant kind, expiry, limits, allowed destinations. |
| `GET /v1/audit-log?limit=&cursor=` | `policies:read` | Newest first, cursor paging. |

Forwarded routes (YARP, `appsettings.json` → `ReverseProxy`):

| Path | Upstream | Token `aud` | Scope |
|---|---|---|---|
| `/v1/endpoints*` (including `POST /v1/endpoints/{id}/secret:rotate` and subscriptions) | webhook-service `http://localhost:5101` | `webhook-service` | `endpoints:manage` |
| `POST /v1/events` | webhook-service | `webhook-service` | `events:write` (plus the daily quota) |
| `GET /v1/events*` | webhook-service | `webhook-service` | `events:read` |
| `GET /v1/deliveries*` | webhook-service | `webhook-service` | `events:read` |
| `POST /v1/deliveries/{id}:replay` and `:cancel` | webhook-service | `webhook-service` | `deliveries:replay` |
| `GET /v1/stats/overview` (and any other `/v1/stats/*`) | webhook-service | `webhook-service` | `events:read` |
| `GET /v1/stats/queue` | job-service | `job-service` | `events:read` (YARP route `job-stats`, `Order: -1`, so it wins over the webhook `stats` catch-all) |
| `/v1/simulator/*` | simulator `http://localhost:5103` | `simulator` | `endpoints:manage` |
| `GET /v1/jobs*`, `GET /v1/workers*` | job-service `http://localhost:5102` | `job-service` | `events:read` |
| `POST /v1/jobs/{id}:cancel` | job-service | `job-service` | `deliveries:replay` |

`RouteScopes` is one table and is **deny-by-default**: any `/v1` path or method that isn't listed gets 404 at the Gateway, even if a service would answer it.

**`/internal/*` is never routed.** It is the service-to-service API, protected by `X-RelayGrid-Internal-Token`, and it is closed three ways:
* the authentication middleware answers 404 for any `/internal` path before routing;
* start-up fails if a YARP route matches anything outside `/v1/` (`IdentityForwarding.ValidateRoute`, tested);
* a client-sent `X-RelayGrid-Internal-Token` is stripped on arrival and again by the YARP transforms. The jobs/workers/simulator scope mapping is my choice, because SECURITY.md §3 doesn't name scopes for them. Add new routes to `src/Gateway/RelayGrid.Gateway/Edge/RouteScopes.cs` and to the YARP config.

## 2. Design

### 2.1 Request pipeline (order matters)

1. `CorrelationMiddleware` removes any client-supplied `X-RelayGrid-Dev-Tenant`, `X-RelayGrid-Identity` and `X-RelayGrid-Internal-Token` headers before anything else can see them. It accepts the client's `X-Correlation-Id` if it is a safe token (`[A-Za-z0-9._-]`, at most 128 characters); otherwise it generates one. The id is forwarded, echoed on the response, put in the log scope and added as `correlationId` to every Problem Details body.
2. `ApiKeyAuthenticationMiddleware` resolves the route requirement (unknown route → 404). It reads the key from `Authorization: Bearer rg_…` or `X-Api-Key`; two different keys, or a non-Bearer scheme, give 401 `invalid_request`. It verifies the key and checks the scope.
   * Missing key: 401 with `WWW-Authenticate: Bearer realm="RelayGrid"`.
   * Invalid key: 401 with `error="invalid_token"`.
   * Missing scope: 403 with `error="insufficient_scope", scope="…"` (RFC 6750 §3).
3. `RateLimitMiddleware` makes one atomic decision across the tenant bucket and, for writes (non-GET/HEAD), the API key's bucket. On `POST /v1/events` it also reserves one unit of the daily quota.
4. `BodyLimitMiddleware` enforces 256 KB for event ingestion (or the tenant's lower `max_payload_bytes`; sandbox = 64 KB) and 16 KB for everything else. A Content-Length over the limit gets 413 at once. Chunked bodies are cut off by a counting stream, and `ProxyErrors` turns YARP's generic 400 into 413.
5. `SandboxDestinationGuard` applies only to `simulator_only` tenants (see §2.5).
6. Endpoints: the Gateway's own minimal APIs, or YARP. YARP removes `Authorization`, `X-Api-Key` and the two reserved headers, then adds the identity token. In Development only, it also adds `X-RelayGrid-Dev-Tenant`.

Bodies are read only after authentication and rate limiting, so an anonymous or over-limit client can't make the Gateway buffer anything.

### 2.2 API keys (ADR-0008)

* **Format:** `rg_<12 chars from a-z2-7>_<43 chars base64url = 32 random bytes>` (59 characters). The parser splits on fixed positions, because base64url secrets can contain `_`.
* **Storage:** `api_keys.secret_hash` = SHA-256 of the ASCII secret part (a check constraint enforces 32 bytes). `prefix` is unique and stored as `character(12)`. The plaintext appears only in the creation or rotation response.
* **Verification:** look up by prefix, then `CryptographicOperations.FixedTimeEquals`. The secret is checked before revoked, expired or tenant-inactive states are revealed, so only a holder of the right secret learns that a key was revoked.
* **Cache:** a private `MemoryCache` per Gateway instance, with a TTL of at most 30 s (`Policy:AuthCacheTtl`, capped in code). The cached entry also carries the tenant policy, so limits travel with the key. Expiry instants (rotation overlap, sandbox expiry) are re-checked on every request, so a cached entry never outlives them.
* **Invalidation:** revoke, rotate and policy updates evict the local entry. They also publish the key prefix on Redis channel `relaygrid:api-keys:invalidate`, and every instance evicts it (measured below 5 s in tests; normally milliseconds). If Redis is down, the TTL bounds staleness to 30 s. When the Redis connection comes back, the whole cache is flushed, because invalidations may have been missed meanwhile.
* **`last_used_at`** is written at most once per cache load (about once per 30 s per instance), not on every request.
* A tenant may hold at most 20 active keys (`Policy:MaxActiveKeysPerTenant`), which bounds sandbox abuse. Rotation is allowed at the limit, because the old key is about to expire.

### 2.3 Rate limiting (ADR-0007)

* **Token bucket in Redis:** one Lua script per request (`RateLimiting/RedisTokenBuckets.cs`).
  * It reads `redis.call('TIME')`, so Gateway clocks don't matter.
  * It refills and checks every bucket, and charges all of them only if all have a token.
  * It stores `{tokens, ts}` per bucket in a hash with `PEXPIRE` set to the time-to-full plus 1 s.
  * Numbers go through `string.format`, because Lua 5.1's `tostring` keeps 14 significant digits and would corrupt microsecond timestamps. I found this while writing the script, not through a failure.
* **Key layout:** `rg:rl:{<tenant>}:t` (tenant) and `rg:rl:{<tenant>}:k:<keyId>` (per-key writes). They share a `{tenant}` hash tag, so the multi-key script stays inside one Redis Cluster slot.
* **Same rules everywhere:** `TokenBucket.Acquire` is the same arithmetic in C#. It is used by the in-process fallback and by the unit tests (with `FakeTimeProvider`).
* **Parameters:**
  * tenant bucket: `rate_limit_per_sec` / `burst` from `tenant_policies`;
  * key-write bucket: `Gateway:KeyWriteRatePerSec` (20/s) / `KeyWriteBurst` (40);
  * sandbox creation: `Gateway:SandboxCreationsPerHour` (5), as a bucket with rate 5/3600 s and burst 5, keyed by the pseudonymised client address.
* **Fallback when Redis is down:** `RedisConnection` never fails start-up (`AbortOnConnectFail=false`, `BacklogPolicy.FailFast`, 500 ms command timeout). `RateLimiter` uses `InProcessTokenBuckets` whenever Redis isn't connected or a command fails. After a failure, it skips Redis for 5 s (`Redis:RetryAfterFailure`), so an outage adds no per-request latency.
  * Each fallback decision increments the `relaygrid.ratelimit.degraded` counter (meter `RelayGrid.Gateway`).
  * A `DEGRADED` warning is logged once per outage, with an "is back" message on recovery.
  * The `redis` health check reports **Degraded** (HTTP 200), not Unhealthy.
  * The effective limit is then `limit × instances`, as ADR-0007 says.
* **Headers:** draft-ietf-httpapi-ratelimit-headers **revision 11** (2026-05-23, the current one on datatracker when checked on 2026-10-20). Example:
  ```
  RateLimit-Policy: "tenant";q=20;w=10, "key-write";q=40;w=2, "daily-events";q=500;w=86400
  RateLimit: "tenant";r=17;t=2, "key-write";r=39;t=1, "daily-events";r=499;t=15245
  ```
  * Token-bucket mapping: `q` = burst, `w` = seconds to refill an empty bucket, `r` = whole tokens left, `t` = seconds until full.
  * A 429 adds `Retry-After` (the wait for the next token; the draft gives it precedence) and Problem Details with `policy` and `retryAfterSeconds`.
  * SECURITY.md §7 says "the exact draft revision will be recorded at implementation": this is that record.
* **Daily event quota:** `rg:quota:{<tenant>}:yyyyMMdd` (UTC day, kept 48 h). A Lua script atomically increments the counter and refuses past the limit. The reservation is released if the service doesn't answer 2xx, so the quota counts accepted events, not attempts. When exceeded: 429 with `Retry-After` = seconds to UTC midnight. The fallback is an in-process counter.
* **Metrics:** `relaygrid.ratelimit.rejected{policy}` and `relaygrid.ratelimit.degraded{operation}`. There is no exporter yet (OpenTelemetry is M4).

### 2.4 Internal identity token (SECURITY.md §2)

* JWT, **ES256 only**, created and checked with `Microsoft.IdentityModel.JsonWebTokens` 8.23.0.
  * Header: `kid` = the first 16 hex characters of the SHA-256 of the public key, to allow future rotation.
  * Claims: `iss=relaygrid-gateway`, `aud=<cluster Audience metadata>`, `sub=key_…`, `tenant_id`, `tenant_kind` (`standard` | `sandbox`), `scope` (space-separated), `jti`, `iat`, `nbf`, `exp` (60 s).
* A new token is minted per forwarded request. Signing costs about 0.1 ms, and the token is valid only for the one target service.
* **Verifier:**
  * ES256 only, so `alg=none` and HS256-with-the-public-key are rejected; both are tested.
  * It requires `exp` and `aud`, and checks the issuer and audience.
  * Lifetime is checked against the injected `TimeProvider`, with a 5 s skew.
  * Errors are short codes, safe to log: `expired_or_not_yet_valid`, `wrong_audience`, `bad_signature`, …
* **Keys:**
  * Gateway: `InternalIdentity:PrivateKey`, falling back to `RG_IDENTITY_PRIVATE_KEY`.
  * Services: `InternalIdentity:PublicKey`, falling back to `RG_IDENTITY_PUBLIC_KEY`.
  * Format: PEM text or base64 of PEM. P-256 is enforced.
  * The Gateway refuses to start without the private key, with a message that names the script to run.
* **Transition aid:** `Gateway:ForwardDevTenantHeader` is true only in `appsettings.Development.json`, and start-up throws if it is enabled outside Development (tested).

### 2.5 Sandbox tenants (ADR-0009)

* `POST /v1/sandbox` writes, in one transaction:
  * a tenant (`kind=sandbox`, `expires_at = now + 24 h`; a check constraint requires the expiry for sandboxes);
  * a policy: 2 req/s, burst 20, 500 events/day, 64 KB payloads, `simulator_only`;
  * a first key with every scope;
  * audit rows `sandbox.created`, `policy.created` and `api_key.created` (actor `anonymous`, with the pseudonymised IP).
* Expired sandboxes fail authentication at once ("This tenant has expired or is disabled."). `SandboxCleanupService` purges them every hour, in batches of 500: keys, policy and sessions by cascade, and audit rows explicitly (sandboxes have no audit retention, DATA_MODEL.md).
* **SSRF rule:** for `simulator_only` tenants, `POST /v1/endpoints` and `PATCH /v1/endpoints/{id}` bodies are parsed at the Gateway.
  * Every top-level property named `url`, in any letter case, must have the same scheme, host and port as `Policy:SimulatorBaseUrl` (Development `http://localhost:5103`), a path under its path, and no user info. Otherwise the answer is 403 "Destination not allowed for sandbox tenants", naming the allowed base URL.
  * Checking all case variants and duplicates closes the gap between this parser and the Webhook Service's case-insensitive, last-one-wins binding.
  * Bodies that aren't a JSON object get 400 and are not forwarded, so a parser difference can't smuggle a URL past the check.
  * `PATCH` without `url` and subscription calls pass through.
  * The body reaches the service byte for byte (tested).
* `sandbox_sessions` exists as a table, but **no rows are written yet**. The ADR-0009 browser session token isn't built: the web UI can hold the sandbox's API key in `sessionStorage` instead. See §8.

### 2.6 Audit log

* Actions: `tenant.created`, `sandbox.created`, `policy.created`, `policy.updated` (with before/after values), `api_key.created`, `api_key.rotated`, `api_key.revoked`.
* Columns: actor (`key_…`, `anonymous` or `cli`), target, `ip_hash`, and `details` as jsonb (prefixes, scopes, names; never secrets).
* `ip_hash` is a truncated SHA-256 of the address: a pseudonym, not anonymisation.
* Ids come from `MonotonicUuid.NextV7`, a UUIDv7 with a 12-bit counter (RFC 9562 §6.2, method 1). `Guid.CreateVersion7()` is random within a millisecond, so the three rows written by one sandbox creation came back in random order. The counter fixes "newest first" ordering and cursor paging.
* There is no foreign key to tenants: audit rows outlive what they describe (except purged sandboxes).

### 2.7 Other decisions

* **Explicit `GatewayApp.Main`** instead of top-level statements. The test project also references the Webhook Service's global `Program`, and the Simulator branch did the same thing for the same reason. `WebApplicationFactory<GatewayApp>` works unchanged.
* **No global tenant query filters in `PolicyDbContext`:** authenticating a key is a cross-tenant lookup by nature. Every tenant-scoped query filters explicitly, and foreign ids return 404 (tested).
* **Timestamps** are truncated to microseconds before storage (`DbTime`, same rule as the Webhook Service).
* **Redis address `127.0.0.1`**, not `localhost`: on Windows a refused `::1` attempt costs about 2 s, longer than the connect timeout. The first run showed "Degraded" because of this.
* **`REDIS_PASSWORD` fallback** applies only when `Redis:Password` is absent. An explicit empty value means "no password", which the tests rely on even when .env is loaded in the shell.
* **Gateway health:**
  * `/health/live` has no checks;
  * `/health/ready` has PostgreSQL (ready) and Redis (Degraded on failure, so HTTP 200 and the instance stays in rotation).
* **OpenAPI (`/openapi/v1.json`) and Scalar (`/scalar`)** in Development only. They cover only the Gateway-owned routes, with an `X-Api-Key` security scheme. Telemetry, agent, MCP, developer tools, default fonts and the client button are all off, as in the Webhook Service.
* **CLI modes** (`dotnet run -- <command>`; they run and exit). Configuration errors print a one-line message, not a stack trace.
  * `migrate`
  * `create-tenant <name>`: Development only; otherwise exit 2.
  * `set-policy <tenant-id> [--rate-per-sec N] [--burst N] [--daily-quota N] [--max-payload-bytes N]`: audited; it is the only way to change limits for now.

## 3. Configuration reference

| Key | Default | Notes |
|---|---|---|
| `ConnectionStrings:Policy` | Development: `Host=127.0.0.1;Port=55432;Database=relaygrid;Username=rg_policy` | Password from `RG_POLICY_DB_PASSWORD` if absent. |
| `Redis:Connection` | `127.0.0.1:6379` | Password from `REDIS_PASSWORD` unless `Redis:Password` is set (even to empty). |
| `Redis:CommandTimeout` / `ConnectTimeout` / `RetryAfterFailure` | 500 ms / 2 s / 5 s | |
| `InternalIdentity:PrivateKey` | env `RG_IDENTITY_PRIVATE_KEY` | Base64 PEM or PEM. `Lifetime` 60 s, `ClockSkew` 5 s. |
| `Gateway:ForwardDevTenantHeader` | false (Development: true) | Throws at start-up outside Development. |
| `Gateway:KeyWriteRatePerSec` / `KeyWriteBurst` | 20 / 40 | |
| `Gateway:SandboxCreationsPerHour` | 5 | Per client address. |
| `Policy:SimulatorBaseUrl` | Development: `http://localhost:5103` | Empty means sandboxes can't register any endpoint (a warning is logged). |
| `Policy:SandboxLifetime` / `KeyRotationOverlap` / `AuthCacheTtl` / `SandboxCleanupInterval` | 24 h / 24 h / 30 s (max) / 1 h | |
| `Policy:Standard` / `Policy:Sandbox` | 50/s, burst 100, 100k/day, 256 KB / 2/s, burst 20, 500/day, 64 KB | Defaults for new tenants. |
| `ReverseProxy:*` | Clusters `webhook-service`, `simulator`, `job-service` | Each cluster needs `Metadata.Audience` (validated at start-up). |

**Client address:** the Gateway uses `Connection.RemoteIpAddress`. Behind a cloud load balancer, add `UseForwardedHeaders` with the provider's proxy list before deploying; otherwise every visitor shares one sandbox-creation bucket.

## 4. Shared-file changes (all additive)

| File | Change |
|---|---|
| `RelayGrid.slnx` | 3 projects; new `/src/Gateway/` folder (CRLF kept) |
| `Directory.Packages.props` | `StackExchange.Redis 3.4.5`, `Yarp.ReverseProxy 2.3.0`, `Microsoft.IdentityModel.JsonWebTokens 8.23.0`, `Testcontainers.Redis 4.16.0`, `Microsoft.Extensions.TimeProvider.Testing 10.11.0` |
| `tests/UnitTests/RelayGrid.UnitTests.csproj` | references the Gateway; TimeProvider.Testing |
| `tests/IntegrationTests/RelayGrid.IntegrationTests.csproj` | references the Gateway; Testcontainers.Redis |
| `tests/IntegrationTests/Infrastructure/` | new files only: `RedisFixture`, `DownstreamStub` (both assembly fixtures), `GatewayFactory` (+ `LogCapture`). `DatabaseFixture` and `WebhookServiceFactory` are untouched. |
| `scripts/setup/init-env.sh` | generates `RG_IDENTITY_PRIVATE_KEY` / `RG_IDENTITY_PUBLIC_KEY` (openssl, P-256, base64 PEM). On an existing .env that lacks them, it **appends the pair and changes nothing else** (exit 0). |
| `.env.example` | the two variables with the placeholder `generated-by-init-env` |

The package versions were checked on nuget.org on 2026-10-20. StackExchange.Redis 3.4.5 (published 2026-10-13) is the current stable release, and its API used here (`ScriptEvaluateAsync`, `RedisChannel.Literal`, pub/sub) is unchanged from 2.x.

**Merge note:** the Simulator branch (`claude/failure-simulator-347056`) also edits `RelayGrid.slnx`, `Directory.Packages.props`, the integration-test csproj and `DatabaseFixture.cs`. Expect textual conflicts in the first three; both sides only add lines. My Gateway tests use the shared database through `WebhookServiceFactory.Database`, with no private database, so they don't need the Simulator's `CreateDatabaseAsync` lock.

## 5. Commands (as run)

```bash
set -a; . ./.env; set +a          # from the main checkout; .env now includes the identity key pair
```
```bash
bash scripts/setup/init-env.sh    # on an existing .env: appends RG_IDENTITY_* only
```
```bash
dotnet run --project src/Gateway/RelayGrid.Gateway -- migrate
```
```bash
dotnet run --project src/Gateway/RelayGrid.Gateway              # http://localhost:5100, explorer at /scalar
```
```bash
dotnet run --project src/Gateway/RelayGrid.Gateway -- create-tenant acme
```
```bash
dotnet ef migrations add <Name> --project src/Services/PolicyService/RelayGrid.Policy --startup-project src/Gateway/RelayGrid.Gateway --output-dir Infrastructure/Migrations
```

`DOTNET_CLI_TELEMETRY_OPTOUT=1` was set for every command. Nothing was pushed, and no remote exists.

## 6. Actual results

* **Build:** `dotnet build RelayGrid.slnx` gives **0 warnings, 0 errors**.
* **Tests:** `dotnet test` gives **324 passed, 0 failed** (unit 228, of which 98 are new; integration 96, of which 45 are new), against real PostgreSQL 18.6, RabbitMQ 4.3.6 and Redis 8.2.2 containers. The 45 Gateway integration tests passed on their first run.
* **Migrations:** `20261019193239_InitialPolicySchema` is applied to local Compose as `rg_policy`. `\dt policy.*` lists `api_keys`, `audit_log`, `sandbox_sessions`, `tenant_policies`, `tenants` and `__ef_migrations_history`, all owned by `rg_policy`.
* **Identity keys:** a pair was appended to the owner's `.env` by the new `init-env.sh` path. Nothing else in `.env` changed (verified by comparing key names before and after).
* **Manual smoke run (2026-10-20, through http://localhost:5100).** The Webhook Service on :5101 was the instance another session had running (main code), so my own copy didn't bind.
  1. `POST /v1/sandbox` → 201 with tenant `01a155b2-…`, key `rg_az5lzjzdpmsi_…` and `expiresAt` +24 h. Headers: `RateLimit-Policy: "sandbox-create";q=5;w=3600`.
  2. `POST /v1/endpoints` `{"url":"https://api.example.com/hooks"}` → **403**, never forwarded.
  3. `POST /v1/endpoints` `{"url":"http://localhost:5103/hooks/scn_smoke",…}` → **201** from the Webhook Service (`ep_01a155b2f9e6…`). The service resolved the tenant from the forwarded dev header.
  4. `POST /v1/endpoints/{id}/subscriptions` → 201.
  5. `POST /v1/events` (X-Api-Key, Idempotency-Key) → **202** with one delivery. Headers:
     ```
     RateLimit-Policy: "tenant";q=20;w=10, "key-write";q=40;w=2, "daily-events";q=500;w=86400
     RateLimit: "tenant";r=17;t=2, "key-write";r=39;t=1, "daily-events";r=499;t=15245
     ```
  6. `GET /v1/events` → the event.
  7. 25 rapid `GET /v1/events` → 23 × 200, then **429**. The next request got 429 with `Retry-After: 1`, `RateLimit: "tenant";r=0;t=10` and Problem Details `{"title":"Too many requests","policy":"tenant","retryAfterSeconds":1,…,"correlationId":"…"}`.
  8. `create-tenant smoke-acme` printed the tenant id, key id, scopes and key (shown once). `set-policy <id> --rate-per-sec 5 --burst 10` was applied and audited (`policy.updated`, actor `cli`). Outside Development, `create-tenant` prints a one-line refusal (exit 2), or the missing-connection-string message (exit 1).
  9. Redis held `rg:rl:ip:<hash>:sandbox` and `rg:quota:{<tenant>}:20261019`. Tenant buckets had already expired, as designed: they expire once full.
* **First-run problem found and fixed:** with `Redis:Connection=localhost:6379`, the readiness check said Degraded, because the 1 s connect timeout lost to Windows' ~2 s refused-`::1` retry. Changed to `127.0.0.1` and a 2 s timeout.

## 7. Test coverage

**Unit tests** (`tests/UnitTests/Gateway`):

* key format, uniqueness (2,000 keys), 32-byte secret, SHA-256-only storage, constant-time verification, 11 malformed forms, underscores inside secrets, key-id parsing;
* token-bucket math with `FakeTimeProvider`: burst, refill at the exact millisecond, cap, Retry-After, time-to-full, all-or-nothing across buckets, per-key independence, clock going backwards;
* JWT: round trip, header and claims, expiry at exactly lifetime + skew, a token from the future, wrong audience, tampered payload, tampered signature, another key, `alg=none`, HS256 algorithm confusion, garbage input, key loading, issuer refusing a public key;
* route-scope table and deny-by-default;
* the sandbox URL rule (user-info trick, look-alike hosts, base paths);
* correlation-id sanitising;
* exact draft-11 header strings, quota day boundaries;
* monotonic UUIDv7 order (byte-wise, as PostgreSQL sorts).

**Integration tests** (`tests/IntegrationTests/Gateway`; Testcontainers PostgreSQL + Redis; `DownstreamStub` is a real Kestrel app standing in for the services):

* **Auth (14):**
  * 401 + challenge;
  * four kinds of invalid key;
  * Bearer vs X-Api-Key;
  * conflicting or Basic credentials;
  * a 10-route scope matrix (403 with `insufficient_scope`, plus pass-throughs);
  * unknown route 404, never forwarded;
  * no scope escalation;
  * the secret shown once and lists without secrets;
  * a revoked key rejected at once;
  * **revocation reaching a second instance via pub/sub in under 5 s**;
  * **rotation overlap** (both keys work, `rotating` status, 409 on re-rotate);
  * the old key rejected after a 1 s overlap;
  * foreign key ids 404;
  * no plaintext in the DB (keys and audit) or in captured logs.
* **Rate limits (6):**
  * 429 with Retry-After ≈ 1/rate and `RateLimit-Policy`/`RateLimit` headers;
  * headers on proxied responses;
  * **two Gateway instances sharing one Redis allow exactly the burst (4 of 10)**;
  * **Redis down (port 1): the fallback allows exactly the burst, readiness 200 "Degraded", DEGRADED logged**;
  * the per-key write bucket;
  * **the daily quota**: a 400 releases its unit, the third event gets 429 until midnight, and reads are unaffected.
* **Sandbox (9):**
  * creation fields and the key working;
  * **per-IP limit** (2/hour configured: third 429 with Retry-After ≈ 30 min, another address still 201);
  * **simulator-only rule**: 8 refused cases (including `URL`/`url` duplicates, user-info, metadata IP, non-string, malformed JSON, array) and 3 allowed, checked by whether the stub received them;
  * the body forwarded byte for byte;
  * standard tenants unrestricted;
  * an expired sandbox rejected, then purged with keys, policy and audit rows;
  * purge leaves live data alone;
  * **audit rows** (8 actions in exact newest-first order, actors, before/after policy, IP hash, no secrets);
  * cursor paging.
* **Proxy (16):**
  * the stub receives a **valid ES256 token** (tenant, principal, scopes) and the **dev tenant header**, and **none of** the client's forged dev tenant, forged identity token, Authorization or X-Api-Key;
  * the audience per cluster (5 routes; the token fails against another audience);
  * the sandbox kind in the token;
  * correlation id generated, echoed and forwarded; unsafe ids replaced; included in Problem Details;
  * the dev header off when disabled;
  * **Production refuses `ForwardDevTenantHeader`**;
  * 413 for events over 256 KB, management bodies over 16 KB and a chunked over-limit body, never forwarded; 200 KB and 15 KB pass;
  * the sandbox 64 KB event limit;
  * 502 Problem Details when a service is down;
  * service responses passed through unchanged;
  * health, OpenAPI content and `/scalar`.

## 8. Limitations and follow-ups

* **Webhook Service, Simulator and Job Service still trust `X-RelayGrid-Dev-Tenant`.** Until they verify the identity token, anyone who can reach :5101/:5103/:5102 directly bypasses the Gateway. This is the documented transition; see §9.
* **Sandbox data in other schemas isn't purged.** The hourly job removes only `policy` rows. Endpoints, events and scenarios of expired sandboxes stay in `webhooks`/`simulator` until those services get retention jobs, or a `tenant.purged` integration event via the outbox (suggested).
* **`sandbox_sessions` is unused** (no browser session token yet, ADR-0009). The dashboard can keep the sandbox API key in `sessionStorage` for now.
* **No policy-change API:** limits change only through `set-policy` (CLI, audited). An admin API needs owner roles, which are out of MVP scope.
* **Per-IP limiting needs forwarded headers** behind a cloud proxy (§3). Unauthenticated 401 floods aren't rate-limited: each one is a cheap prefix lookup, but repeated unknown prefixes reach PostgreSQL. Consider a per-IP failure bucket before going public.
* **Redis Cluster:** the scripts use hash tags, but only a single node was tested.
* **No metrics exporter yet** (M4). The counters exist on meter `RelayGrid.Gateway`.
* **Daily quota during a Redis outage** is per instance, and in-process counts are lost on restart.
* **The JWT verifier accepts one public key.** The `kid` header is set, so a two-key rotation is a small change.

## 9. What the Webhook Service and other services must change to adopt the identity token

Do these in the same change as the merge, per service. The Gateway already sends the token on every forwarded request.

1. **Project reference:** `src/BuildingBlocks/RelayGrid.Security/RelayGrid.Security.csproj`.
2. **Program.cs**, replacing the DevAuth guard and filter:
   ```csharp
   using RelayGrid.Security.Identity;
   // services
   builder.Services.AddInternalIdentityVerifier(builder.Configuration, audience: "webhook-service"); // "simulator", "job-service"
   // pipeline
   app.MapGroup("/v1")
       .RequireInternalIdentity()                 // 401 Problem Details without a valid X-RelayGrid-Identity
       .AddEndpointFilter(IdentityTenantFilter.InvokeAsync)
       .MapEndpointsApi()
       .MapEventsApi();
   ```
3. **A tenant filter** (replacing `DevTenantFilter`):
   ```csharp
   internal static class IdentityTenantFilter
   {
       public static ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
       {
           var identity = context.HttpContext.GetInternalIdentity()!;   // set by RequireInternalIdentity
           context.HttpContext.RequestServices.GetRequiredService<TenantContext>().Set(identity.TenantId);
           return next(context);
       }
   }
   ```
   Optional defence in depth: check `identity.HasScope("events:write")` and so on per route. The Gateway already enforces scopes.
4. **Configuration:** `InternalIdentity:PublicKey` empty in appsettings. The value comes from `RG_IDENTITY_PUBLIC_KEY` in .env, which the Gateway's `init-env.sh` change writes. Production: set the env var or a secret.
5. **Delete** `DevTenantFilter`, `DevTenantOpenApi`, `DevAuth:*` settings and the Production guard. Update the OpenAPI/Scalar setup: direct calls to the service now need a token, so the explorer should point at the Gateway's `/scalar` or document that.
6. **Gateway:** set `Gateway:ForwardDevTenantHeader` to false in `appsettings.Development.json` once **all** upstream services verify tokens (or delete the option).
7. **Tests:** `WebhookServiceFactory.CreateClientForTenant` should mint a token:
   ```csharp
   var (priv, pub) = IdentityKeys.Generate();   // once per fixture; pass pub as InternalIdentity:PublicKey via UseSetting
   var issuer = new InternalIdentityIssuer(IdentityKeys.LoadPrivate(priv), new InternalIdentityOptions(), TimeProvider.System);
   client.DefaultRequestHeaders.Add("X-RelayGrid-Identity", issuer.Issue(new InternalIdentity(tenantId, "key_test", Scopes), "webhook-service"));
   ```
   A 60 s token is fine for a test; mint per request if a test runs longer. Add tests for: no token → 401; a token for another audience → 401; an expired token → 401.
8. **Job Service internal API** (`/internal/v1/...`): not routed through the Gateway, so it keeps its own service credential (SECURITY.md §2).
9. **Docs to update when merging** (not edited here, by instruction):
   * SECURITY.md §2/§7/§11: mark the controls implemented and record header draft-11;
   * SERVICE_CATALOG gateway status line;
   * ADR-0002/0007/0008/0009 status → Accepted;
   * DATA_MODEL `policy` schema → implemented;
   * IMPLEMENTATION_STATUS, TEST_RESULTS, TASK_BOARD, CHANGELOG, SESSION_HANDOFF, README.

## 10. Follow-up (2026-10-20): routes for the services now on main

The main session reported the Webhook Service and Job Service routes that landed on main (`e984e93`, `06a4155`). I merged `main` into this branch locally (never pushed) and tested against them.

* **Merge:**
  * conflicts in `RelayGrid.slnx`, both test csproj files and `scripts/setup/init-env.sh` were resolved by keeping both sides;
  * `init-env.sh` now uses main's `--add-missing` mode and also renders the identity key pair, generated once per run so the two keys always match;
  * my test stub's `ReceivedRequest` record was renamed `ForwardedRequest`, because main's `StubReceiver.cs` declares the same name.
* **Routes:** added `GET /v1/stats/queue` → job-service. The Webhook Service's `/v1/deliveries*` (incl. `:replay` and `:cancel`), `/v1/endpoints/{id}/secret:rotate` and `/v1/stats/overview`, and the Job Service's `/v1/jobs*` and `/v1/workers`, were already covered by the existing route table. They now have explicit unit and integration tests.
* **`/internal` hardening:** as described in §1. Tests send `/internal/…`, `/INTERNAL/…`, `/v1/../internal/…` and `/v1/internal/…` with a valid key and a guessed internal token: all get 404, and nothing is forwarded.
* **Entry points:** the Gateway's marker is `RelayGrid.Gateway.GatewayApp`, which already sits alongside main's `WebhookServiceEntryPoint` and `JobServiceEntryPoint` in the merged test projects.
* **Smoke run through :5100,** against main's Webhook Service (:5101) and Job Service (:5102), which another session had running. With a sandbox key:

  | Request | Status |
  |---|---|
  | create endpoint (Simulator URL) | 201 |
  | subscribe | 201 |
  | `secret:rotate` | 200 |
  | event | 202 |
  | `GET /v1/deliveries` | 200 |
  | `GET /v1/deliveries/{id}` | 200 |
  | `:cancel` | 200 |
  | `:replay` | 409 "Not replayable" (the service's own answer for a cancelled delivery) |
  | `GET /v1/stats/overview` | 200 |
  | `GET /v1/stats/queue` | 200 |
  | `GET /v1/jobs` | 200 (the job for this delivery) |
  | `GET /v1/workers` | 200 |
  | `GET /internal/v1/deliveries/{id}/dispatch` | 404 at the Gateway |

* **Results on the merged tree:** `dotnet build RelayGrid.slnx` gives 0 warnings, 0 errors. `dotnet test` gives **414 passed, 0 failed**. The Gateway's share is 104 unit and 57 integration tests (was 98 and 45).
