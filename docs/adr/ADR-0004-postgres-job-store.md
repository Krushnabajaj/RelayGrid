# ADR-0004: PostgreSQL is the system of record for jobs; RabbitMQ carries integration events

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Delivery jobs need durable state, delayed retries (seconds to hours), crash recovery, protection against concurrent execution, cancellation, execution history and a queryable backlog. A message broker on its own does not provide all of these.

## Options considered
1. **RabbitMQ as the job queue** (message = job; delays through TTL and dead-letter exchanges or the delayed-message plugin). Fast push, but delayed retries need a plugin or a queue per delay; there is no queryable state ("show me jobs due in the next hour"); message loss or duplication directly loses or duplicates jobs; a queued message cannot be cancelled.
2. **PostgreSQL job table only, polling.** Durable, queryable, transactional. Pure polling adds latency or load, and constant polling stops a serverless PostgreSQL from ever suspending.
3. **PostgreSQL job table as the source of truth, plus RabbitMQ for inter-service events and wake-ups.** Claims through `FOR UPDATE SKIP LOCKED`, leases with fencing tokens, an adaptive timer for due jobs, and a long safety sweep.
4. A library (Hangfire, Quartz.NET, MassTransit scheduler): proven, but it hides exactly the mechanisms this project sets out to show.

## Decision
Option 3.

## Rationale
* Job creation is idempotent (unique `dedup_key`), so duplicate messages cannot create duplicate jobs, and a sweep can re-request a delivery whose message was lost.
* A delayed retry is just `run_at = now() + backoff`. No broker plugin is needed.
* `SKIP LOCKED` gives safe competing consumers across many workers; fencing tokens stop zombie workers from overwriting state.
* RabbitMQ still earns its place: services do not share databases, so they need a broker for integration events. It gives low-latency wake-ups and absorbs bursts while the Job Service is down.

## Consequences
* Job throughput is bounded by PostgreSQL write capacity. The k6 runs in [PERFORMANCE_RESULTS.md](../PERFORMANCE_RESULTS.md) show the job store keeping pace at 100 events a second on a laptop; the limits found were elsewhere.
* The claim, lease and recovery code is ours to get right, so it is covered by Testcontainers-based concurrency tests.

## Verification
`JobStoreTests`: 6 workers claiming 300 jobs concurrently claim each exactly once; a job is not claimed before `run_at`; a worker whose lease expired cannot complete the job after recovery requeued it (fencing); creating the same delivery job twice yields one job. `DeliveryPipelineTests` cover drain and release on shutdown. `OutboxRelayTests` shows an idle relay issues no queries until signalled.
