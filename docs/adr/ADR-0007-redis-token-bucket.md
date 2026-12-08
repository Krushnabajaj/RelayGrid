# ADR-0007: Per-tenant token-bucket rate limiting in Redis at the Gateway

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Tenants must be limited fairly, the limit must hold across several Gateway instances, and it must be clear whether a limit is global or per instance.

## Options considered
1. ASP.NET Core's built-in `RateLimiter` (in memory): simple, but per instance only.
2. Fixed window counter in Redis: one `INCR`; allows double bursts at window edges.
3. Sliding window log: exact; memory grows with the request rate.
4. Sliding window counter: a good approximation, two keys.
5. **Token bucket in Redis through an atomic Lua script**: a smooth rate with a configurable burst; one round trip; the state is two numbers per tenant.

## Decision
Option 5, at the Gateway, keyed by tenant (and by API key for write requests). If Redis is unavailable, fall back to an in-process token bucket with the same parameters and count those decisions in a `degraded` metric.

## Rationale
A token bucket maps directly to how customers think ("100 requests a second, bursts of 200"). Redis coordinates the limit across instances; Lua makes the read-modify-write atomic; Redis server time avoids clock skew between Gateway instances.

## Consequences
* During a Redis outage the effective limit becomes `limit × gateway instances`. That is documented and visible in metrics. Degraded limiting is preferred over failing every request.
* Each request costs one Redis round trip.
* Daily event quotas are a separate Redis counter with a day-scoped key, enforced on event ingestion.

## Verification
Unit tests of the bucket maths (`TokenBucketTests`). `RateLimitTests` against a real Redis: 429 with `RateLimit` and `Retry-After` headers; two Gateway instances sharing one bucket enforce one global limit; with Redis down, the in-process fallback still limits and readiness reports degraded; writes are also limited per API key; the daily quota.
