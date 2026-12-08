# RelayGrid Security Model

> **Status: PROPOSED (2026-10-19).** None of these controls are implemented yet. Each control lists the test that must pass before it can be marked *Tested* in [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md).

## 1. Assets and threats

| Asset | Threat | Primary control |
|---|---|---|
| Tenant API keys | Theft from DB, logs, or screenshots | Store only SHA-256 hash; show plaintext once; redact in logs; prefix lets users identify keys without the secret |
| Endpoint signing secrets | Theft enables forging webhooks | Encrypted at rest (AES-GCM), never returned after creation except via explicit rotate/reveal with audit |
| Tenant data (events, endpoints, history) | Cross-tenant access | Tenant resolved only from authenticated identity; global query filters; 404 on foreign ids; tests per endpoint |
| Internal network / cloud metadata | SSRF via endpoint URLs | Connect-time IP validation, no redirects, HTTPS only, demo tenants limited to the Simulator |
| Service availability | Floods, oversized payloads, slow endpoints tying up workers | Token-bucket rate limit, daily quotas, request size limit, bounded timeouts, worker concurrency cap |
| Webhook receivers | Replay of captured webhooks | Signed timestamp; receivers reject if older than 5 minutes (documented, enforced by the Simulator) |

## 2. Authentication

**API keys (programmatic access).**
Format: `rg_<prefix>_<secret>` where `prefix` is 12 random base32 chars (public, indexed) and `secret` is 32 random bytes base64url. The database stores `SHA-256(secret)`.
Why a fast hash rather than bcrypt/Argon2: the secret has 256 bits of entropy, so brute force is infeasible regardless of hash speed; slow hashes protect *low-entropy passwords* and would add tens of milliseconds to every API call. Comparison is constant-time (`CryptographicOperations.FixedTimeEquals`).
Lifecycle: create (shown once), rotate (new key issued; old key gets an expiry, default 24 h overlap), revoke (immediate in DB; Gateway cache invalidated via Redis pub/sub, worst case cache TTL ≤ 30 s).
Tests: wrong secret with valid prefix → 401; revoked key → 401 after invalidation; expired key → 401; key never appears in logs (log-capture test).

**Dashboard sessions (implemented 2026-10-20).** The dashboard holds an API key, never a password. "Start a sandbox" calls `POST /v1/sandbox`, which creates a 24-hour sandbox tenant (ADR-0009) and returns its first key. A key can also be pasted. The key is kept in the tab's `sessionStorage` (not `localStorage`) and sent only to the dashboard's own origin as `Authorization: Bearer`. The Gateway serves the dashboard and the API from one origin, so no CORS is configured. The separate short-lived browser session token sketched in ADR-0009 (`sandbox_sessions`) is not built. Owner accounts (OIDC) are deferred.

**Service-to-service (implemented).** The Gateway mints a short-lived (60 s) signed internal identity token (JWT, ES256 only, `aud` = target service) containing tenant id, tenant kind, principal id and scopes, one per forwarded request. The Webhook Service, Job Service and Simulator take the tenant for every `/v1` route from it (`RelayGrid.Security.Identity.TenantIdentity`). A present but invalid token (wrong audience, expired, forged) is a 401 even if a development header is also sent. A service fails at start-up if it has no public key, unless `DevAuth:Enabled` (Development) is on. The Gateway holds the private key; services hold only the public key, so a compromised service cannot mint tokens. The Webhook Service's `/internal` dispatch API, called by the Job Service, uses a shared service token (`X-RelayGrid-Internal-Token`) and is never routed by the Gateway. Tests: `TenantIdentityTests` (valid, wrong audience, expired, forged, header refused without DevAuth), and every integration test client now calls with a signed token.

## 3. Authorization and tenant isolation

* `tenant_id` comes **only** from the validated identity, never from the request body, route or query.
* EF Core global query filters on every tenant-owned entity; a dedicated architecture test fails the build if a tenant-owned entity lacks the filter.
* Foreign-tenant resources return `404 Not Found`.
* Scopes: `events:write`, `events:read`, `endpoints:manage`, `deliveries:replay`, `keys:manage`, `policies:read`.
* Planned hardening: PostgreSQL Row-Level Security using `SET LOCAL app.tenant_id` per transaction.
* Tests: for every tenant-scoped route, a second tenant's key receives 404 (generated test matrix).

## 4. Webhook signing (outbound)

Follows the [Standard Webhooks](https://www.standardwebhooks.com/) specification:

```
webhook-id:        dlv_01J...          (stable across retries and replays)
webhook-timestamp: 1760900000          (unix seconds, at send time)
webhook-signature: v1,<base64(HMAC-SHA256(secret, id + "." + timestamp + "." + body))>
```

During secret rotation both the new and previous secret signatures are sent (space-separated) until the previous secret expires. The Simulator verifies signatures and rejects invalid or stale ones with `401`, which is how "invalid signatures are rejected" is demonstrated and tested.

## 5. SSRF and outbound request policy

Applied in a `SocketsHttpHandler.ConnectCallback`, i.e. on the IP actually being connected to, after DNS resolution:

* Blocked: `0.0.0.0/8`, `10.0.0.0/8`, `100.64.0.0/10`, `127.0.0.0/8`, `169.254.0.0/16` (includes `169.254.169.254` metadata), `172.16.0.0/12`, `192.0.0.0/24`, `192.168.0.0/16`, `198.18.0.0/15`, multicast and reserved ranges, `::1`, `fc00::/7`, `fe80::/10`, IPv4-mapped IPv6 of any blocked range.
* URL validation at registration time too (fast feedback), but connect-time is the enforcement point because DNS can change (rebinding).
* HTTPS only; HTTP allowed only for hosts on a configured allow-list in Development (for the local Simulator).
* `AllowAutoRedirect = false`. Ports limited to 443 and 8443 by default (configurable).
* No URL userinfo (`https://user:pass@…` rejected).
* Response body read capped at 64 KB; snippet stored ≤ 2 KB.
* Timeouts: connect 5 s, total per-endpoint (default 10 s, max 30 s).
* Sandbox tenants: `allowed_destinations = simulator_only`.
* Tests: parameterised matrix of blocked literals, hostnames resolving to private IPs (custom resolver in tests), redirect to metadata, IPv6-mapped forms.

## 6. Input limits

* Request body: 256 KB for events (configurable per tenant ≤ 1 MB); 16 KB for other endpoints.
* JSON depth limit 32. Event type names `^[a-z0-9]+(\.[a-z0-9_]+)*$`, ≤ 100 chars.
* Endpoint URL ≤ 2,048 chars.
* Validation errors return RFC 9457 Problem Details with field errors; never stack traces.

## 7. Rate limiting and quotas

Token bucket per tenant (and per API key for writes), stored in Redis and updated atomically by a Lua script. Responses carry `RateLimit-Policy` / `RateLimit` headers (IETF HTTPAPI draft-ietf-httpapi-ratelimit-headers, **revision 11**, recorded at implementation on 2026-10-20) and `Retry-After` on `429`. Daily event quota counted in Redis with a day-scoped key. See ADR-0007 for the Redis-outage fallback.

## 8. Logging hygiene

* Never logged: request/response bodies, `Authorization`, `webhook-signature`, API key secrets, signing secrets, session tokens, connection strings.
* Logged instead: sizes, SHA-256 of payloads, key prefixes, ids.
* A redaction enricher plus a test that captures logs during a full workflow and asserts no secret values appear.
* Public error responses use Problem Details with a `traceId` so support can correlate without leaking internals.

## 9. Secrets management

* Local: `.env` (git-ignored) generated by a setup script; `.env.example` contains only placeholders.
* CI: GitHub Actions secrets. Cloud: the provider's secret manager or encrypted environment variables (decided per provider in DEPLOYMENT_AND_COSTS.md).
* Repository scanning: GitHub secret scanning / push protection (free for public repos) and `gitleaks` in CI.

## 10. Supply chain

* Central package management (`Directory.Packages.props`), pinned versions, `dotnet list package --vulnerable` and `npm audit` in CI, Dependabot, CodeQL (free for public repositories).

## 11. Known gaps (to be kept current)

* No owner accounts, teams or RBAC in the MVP.
* No Row-Level Security in the MVP.
* Internal traffic on a free host may traverse the public internet (TLS, authenticated by tokens, but not network-isolated).
* **Development-only shortcuts in use:**
  * `X-RelayGrid-Dev-Tenant` header sets the tenant when **no** identity token is sent and `DevAuth:Enabled` is true (`appsettings.Development.json` of the Webhook Service, Job Service and Simulator). Start-up throws if it is enabled in Production. Kept so tests, the API explorers and scripts can call a service directly in development; the dashboard and every client go through the Gateway. The Gateway no longer forwards it (`Gateway:ForwardDevTenantHeader` is false).
  * `Endpoints:AllowInsecureHosts` (`localhost`, `simulator`) permits plain-http endpoints in `appsettings.Development.json` only.
