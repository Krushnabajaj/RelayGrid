# RelayGrid security model

Each control below names where it is implemented and the tests that check it. Gaps are listed in [section 11](#11-known-gaps).

## 1. Assets and threats

| Asset | Threat | Primary control |
|---|---|---|
| Tenant API keys | Theft from the database, logs or screenshots | Only a SHA-256 hash is stored; the plaintext is shown once; a public prefix identifies keys without the secret |
| Endpoint signing secrets | Theft enables forged webhooks | Encrypted at rest (AES-256-GCM); returned only when created or rotated |
| Tenant data (events, endpoints, history) | Cross-tenant access | Tenant taken only from the authenticated identity; EF Core query filters; 404 on foreign ids |
| Internal network and cloud metadata | SSRF through endpoint URLs | Connect-time IP validation, no redirects, HTTPS only, sandbox tenants limited to the Simulator |
| Service availability | Floods, oversized payloads, slow endpoints tying up workers | Token-bucket rate limits, daily quotas, body size limits, bounded timeouts, per-endpoint concurrency limit |
| Webhook receivers | Replay of captured webhooks | Signed timestamp; receivers reject anything older than 5 minutes (the Simulator does) |

## 2. Authentication

**API keys.**
Format: `rg_<prefix>_<secret>`, where `prefix` is 12 random base32 characters (public, indexed) and `secret` is 32 random bytes in base64url. The database stores `SHA-256(secret)`.
Why a fast hash rather than bcrypt or Argon2: the secret has 256 bits of entropy, so brute force is infeasible regardless of hash speed. Slow hashes protect *low-entropy passwords* and would add tens of milliseconds to every API call. Comparison is constant-time (`CryptographicOperations.FixedTimeEquals`). See [ADR-0008](adr/ADR-0008-api-key-format-and-hashing.md).
Lifecycle: create (shown once), rotate (a new key is issued; the old one keeps working for a 24 h overlap), revoke (immediate on the instance that handles it; other Gateway instances drop their cached copy through Redis pub/sub, and the cache TTL is at most 30 s).
Tests (`GatewayAuthTests`): invalid keys get 401; a revoked key is rejected at once, and on a second Gateway instance well within the cache TTL; a rotated key stops working when the overlap ends; the plaintext key never reaches the database or the logs.

**Dashboard.** The dashboard holds an API key, never a password. "Start a sandbox" calls `POST /v1/sandbox`, which creates a 24-hour sandbox tenant ([ADR-0009](adr/ADR-0009-public-demo-sandbox-tenants.md)) and returns its first key. A key can also be pasted. The key is kept in the tab's `sessionStorage` (not `localStorage`) and sent only to the dashboard's own origin as `Authorization: Bearer`. The Gateway serves the dashboard and the API from one origin, so no CORS is configured. There are no user accounts.

**Service to service.** The Gateway mints a short-lived (60 s) signed internal identity token (JWT, ES256 only, `aud` set to the target service) containing the tenant id, tenant kind, principal id and scopes, one per forwarded request. The Webhook Service, Job Service and Simulator take the tenant for every `/v1` route from it (`RelayGrid.Security.Identity.TenantIdentity`). A present but invalid token (wrong audience, expired, forged) is a 401, even if a development header is also sent. A service fails at start-up if it has no public key, unless `DevAuth:Enabled` (Development) is on. The Gateway holds the private key; services hold only the public key, so a compromised service cannot mint tokens. The Gateway strips client-supplied internal headers before forwarding.
The Webhook Service's `/internal` dispatch API, called by the Job Service, uses a shared service token (`X-RelayGrid-Internal-Token`, compared in constant time) and is never routed by the Gateway.
Tests: `TenantIdentityTests` (valid, wrong audience, expired, forged, header refused without DevAuth), `ProxyTests` (each service gets a token addressed to it only; internal APIs are never routed; client-supplied internal tokens are stripped). Every integration-test client calls with a signed token.

## 3. Authorization and tenant isolation

* `tenant_id` comes **only** from the validated identity, never from the request body, route or query.
* EF Core named query filters on every tenant-owned entity. An architecture test (`TenantIsolationRulesTests`) fails the build if public API code disables all query filters at once; that pattern caused a real tenant leak during development and is now forbidden.
* Foreign-tenant resources return `404 Not Found`. Integration tests check this for endpoints, events, deliveries and API keys.
* Scopes: `events:write`, `events:read`, `endpoints:manage`, `deliveries:replay`, `keys:manage`, `policies:read`. Routes are deny-by-default (`Edge/RouteScopes.cs`). A key cannot mint a key with scopes it does not hold. Tested by a scope matrix in `GatewayAuthTests`.
* Each service connects to PostgreSQL with its own role, which can only use its own schema ([ADR-0003](adr/ADR-0003-schema-per-service.md)). `SchemaOwnershipTests` and `scripts/database/verify-isolation.sh` check that other roles are denied.

## 4. Webhook signing (outbound)

Follows the [Standard Webhooks](https://www.standardwebhooks.com/) specification ([ADR-0006](adr/ADR-0006-standard-webhooks-signing.md)):

```
webhook-id:        dlv_01J...          (stable across retries and replays)
webhook-timestamp: 1760900000          (unix seconds, at send time)
webhook-signature: v1,<base64(HMAC-SHA256(secret, id + "." + timestamp + "." + body))>
```

During secret rotation both the new and the previous secret's signatures are sent (space-separated) for 24 h. The Simulator verifies signatures and rejects invalid or stale ones with `401`. Tests: the published Standard Webhooks test vector, tampered body, wrong id, wrong secret, stale timestamp, rotation headers (`StandardWebhooksTests`, `HookSignatureTests`), and an end-to-end test where the real Simulator verifies every signed retry.

## 5. SSRF and outbound request policy

Enforced in a `SocketsHttpHandler.ConnectCallback` (`RelayGrid.Outbound.SsrfGuard`), on the IP actually being connected to, after DNS resolution:

* Blocked IPv4: `0.0.0.0/8`, `10.0.0.0/8`, `100.64.0.0/10`, `127.0.0.0/8`, `169.254.0.0/16` (includes the `169.254.169.254` metadata address), `172.16.0.0/12`, `192.0.0.0/24`, `192.168.0.0/16`, `198.18.0.0/15`, documentation, multicast and reserved ranges.
* Blocked IPv6: unspecified and loopback, NAT64, Teredo, 6to4, `fc00::/7`, `fe80::/10`, site-local, multicast, and IPv4-mapped forms of any blocked IPv4 range.
* The URL is also checked at registration (`EndpointUrlPolicy`) for fast feedback: https only, no userinfo, no localhost or private IP literals (including decimal, hex and IPv4-mapped forms), ports 443 and 8443 by default, at most 2,048 characters. Connect time is the enforcement point because DNS can change (rebinding).
* Plain http is allowed only for hosts in `Endpoints:AllowInsecureHosts`, set in Development for the local Simulator.
* `AllowAutoRedirect = false`; a 3xx is a non-retryable failure.
* Response reads are capped at 64 KB; at most 2 KB is stored as a snippet.
* Timeouts: connect 5 s; per-endpoint total default 10 s, range 1 to 30 s.
* Sandbox tenants: `allowed_destinations = simulator_only`, enforced by the Gateway.
* Tests: `EndpointUrlPolicyTests`, `BlockedAddressRangesTests`, `SsrfGuardTests` (rebinding and private answers refused) and an end-to-end test where a hostname resolving to `10.0.0.5` is blocked at connect time. `SandboxTests` checks the Simulator-only rule.

## 6. Input limits

* Request body: 256 KB for events (lower per tenant policy; sandboxes get 64 KB), 16 KB for other routes. Enforced at the Gateway and again in each service, for both `Content-Length` and chunked bodies.
* Event type names match `^[a-z0-9]+(\.[a-z0-9_]+)*$`, at most 100 characters.
* Endpoint URL at most 2,048 characters. At most 100 subscriptions per endpoint.
* Errors are RFC 9457 Problem Details with field errors and a correlation id, never stack traces. Malformed JSON is a 400 in every environment.

## 7. Rate limiting and quotas

Token bucket per tenant, plus one per API key for write requests, stored in Redis and updated atomically by a Lua script that uses Redis server time ([ADR-0007](adr/ADR-0007-redis-token-bucket.md)). Responses carry `RateLimit-Policy` and `RateLimit` headers (draft-ietf-httpapi-ratelimit-headers, revision 11) and `Retry-After` on `429`. A daily event quota is counted in Redis with a day-scoped key. Sandbox creation is limited per client address (5 an hour by default). If Redis is unavailable, an in-process bucket with the same parameters takes over and `relaygrid.ratelimit.degraded` counts those decisions.
Tests (`RateLimitTests`, `SandboxTests`): 429 with headers, two Gateway instances sharing one limit, the Redis-down fallback, per-key write limits, the daily quota and the sandbox creation limit.

## 8. Logging hygiene

* Never logged: request and response bodies, `Authorization`, `webhook-signature`, API key secrets, signing secrets, the internal token, connection strings.
* Logged instead: sizes, ids, key prefixes.
* Tests capture logs during a full delivery (`Secrets_tokens_and_payloads_never_appear_in_logs`) and during key management (`Plaintext_keys_never_reach_the_database_or_the_logs`) and assert that no secret appears.
* Public error responses use Problem Details with a correlation id, so a problem can be traced without leaking internals.

## 9. Secrets management

* Local: `.env` (git-ignored), generated by `scripts/setup/init-env.sh`, which also creates the ES256 identity key pair. `.env.example` contains only placeholders.
* CI needs no secrets: integration tests start their own containers with generated credentials.

## 10. Supply chain

* Central package management (`Directory.Packages.props`) with pinned versions; the dashboard installs from its lockfile (`npm ci`).
* CI fails on any vulnerable NuGet package (`dotnet list package --vulnerable --include-transitive`).
* Container images pin their base image versions and run as a non-root user.

## 11. Known gaps

* No user accounts, teams or role-based access control. Access is per API key and scope.
* No PostgreSQL Row-Level Security; isolation relies on query filters plus a role per schema.
* The internal dispatch API uses a shared token rather than per-service identity.
* The identity-token verifier accepts one public key, so rotating the Gateway's signing key needs a restart of every service.
* The Simulator's hook URL `POST /hooks/{scenarioId}` is unauthenticated apart from the unguessable scenario id and optional signature verification.
* GitHub secret scanning and Dependabot alerts are on for the repository, but CI runs no static analysis (such as CodeQL). The .NET job fails on vulnerable NuGet packages; npm packages are covered by Dependabot alerts only.
* **Development-only shortcuts:**
  * The `X-RelayGrid-Dev-Tenant` header sets the tenant when **no** identity token is sent and `DevAuth:Enabled` is true (`appsettings.Development.json` of the Webhook Service, Job Service and Simulator). Start-up throws if it is enabled in Production. It lets tests, the API explorers and scripts call a service directly; the dashboard and every client go through the Gateway, which does not forward it.
  * `Endpoints:AllowInsecureHosts` (`localhost`, `simulator`) permits plain-http endpoints in `appsettings.Development.json` only.
