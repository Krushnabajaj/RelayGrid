# ADR-0004: PostgreSQL is the system of record for jobs; RabbitMQ carries integration events

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Delivery jobs need: durable state, delayed retries (seconds to hours), crash recovery, protection against concurrent execution, cancellation, execution history and queryable backlog. The brief warns not to assume RabbitMQ alone provides these.

## Options considered
1. **RabbitMQ as the job queue** (message = job; delays via TTL + dead-letter exchanges or the delayed-message plugin). Fast push, but: delayed retries need a plugin or queue-per-delay tricks (the plugin is not available on every hosted plan); no queryable state ("show me jobs due in the next hour"); message loss/duplication directly loses/duplicates jobs; cancellation of a queued message is not possible.
2. **PostgreSQL job table only, polling.** Durable, queryable, transactional. Pure polling adds latency or load, and constant polling prevents serverless Postgres from suspending (Neon Free, see DEPLOYMENT_AND_COSTS.md).
3. **PostgreSQL job table as source of truth + RabbitMQ for inter-service events and wake-ups.** Claims via `FOR UPDATE SKIP LOCKED`, leases with fencing tokens, adaptive timer for due jobs, long safety sweep.
4. A library (Hangfire, Quartz.NET, MassTransit scheduler): proven, but hides exactly the mechanisms this project exists to demonstrate.

## Decision
Option 3.

## Rationale
* Job creation is idempotent (unique `dedup_key`), so duplicate messages cannot create duplicate jobs, and a sweep can re-request a delivery whose message was lost.
* Delayed retry is just `run_at = now() + backoff`. No broker plugin needed.
* `SKIP LOCKED` gives safe competing consumers across many workers; fencing tokens stop zombie workers from overwriting state.
* RabbitMQ still earns its place: services do not share databases, so they need a broker for integration events; it gives low-latency wake-ups and absorbs bursts when the Job Service is down.

## Consequences
* Job throughput is bounded by PostgreSQL write capacity. That is fine for this scale and will be measured with k6 (PERFORMANCE_RESULTS.md).
* We own the correctness of claim/lease/recovery code, so it needs Testcontainers-based concurrency tests.

## Verification
Integration tests: (a) 2+ workers on 1,000 jobs, each executed exactly once per attempt; (b) kill a worker mid-job, job re-runs after lease expiry; (c) stale lease token cannot complete a job; (d) duplicate `delivery.requested` creates one job; (e) idle worker issues no queries between sweeps (query counter).
