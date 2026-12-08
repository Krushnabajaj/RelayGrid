# ADR-0007: Per-tenant token-bucket rate limiting in Redis at the Gateway

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Tenants must be limited fairly, the limit must hold across multiple Gateway instances, and the brief requires honesty about whether limits are global.

## Options considered
1. ASP.NET Core built-in `RateLimiter` (in-memory): simple, but per-instance only.
2. Fixed window counter in Redis: one `INCR`; allows 2× bursts at window edges.
3. Sliding window log: exact; memory grows with request rate.
4. Sliding window counter: good approximation, two keys.
5. **Token bucket in Redis via an atomic Lua script**: smooth rate with a configurable burst; one round trip; state is two numbers per tenant.

## Decision
Option 5, at the Gateway, keyed by tenant (and by API key for write routes). If Redis is unavailable, fall back to an in-process token bucket with the same parameters and emit a `degraded` metric.

## Rationale
Token bucket maps directly to how customers think ("100 requests/s, bursts of 200"). Redis makes the limit coordinated across instances; Lua makes read-modify-write atomic; Redis server time avoids clock skew between Gateway instances.

## Consequences
* During a Redis outage the effective limit becomes `limit × gateway instances`. That is documented and visible in metrics. We prefer degraded limiting over failing all requests.
* Each request costs one Redis command, which counts against the Upstash free quota (500K/month).
* Daily event quotas are a separate counter, enforced at event acceptance.

## Verification
Unit tests of bucket math; Testcontainers Redis test with 2 Gateway instances sharing one bucket; k6 test showing `429` rate and `RateLimit`/`Retry-After` headers; Redis-down test shows fallback.
