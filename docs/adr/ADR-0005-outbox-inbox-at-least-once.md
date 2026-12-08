# ADR-0005: Transactional outbox, idempotent inbox, at-least-once delivery

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Writing to the database and publishing to RabbitMQ involve two systems with no shared transaction. Publishing after commit can lose the message on a crash; publishing before commit can announce data that never committed.

## Options considered
1. Publish after commit, best effort: loses messages on a crash.
2. Distributed transaction (2PC): not supported by RabbitMQ, operationally heavy.
3. **Transactional outbox** (message rows written in the business transaction; a relay publishes them with publisher confirms) **plus an inbox** (the consumer records processed message ids in the same transaction as its effects).
4. A library outbox (MassTransit, Wolverine): solid, but the point is to understand and show the mechanism. Worth revisiting if the hand-written one becomes a maintenance burden.

## Decision
Option 3, hand-written, small and well tested.

## Consequences
* End-to-end semantics are **at-least-once**. Duplicates are expected and handled by the inbox and natural unique keys.
* Message order across the relay is not guaranteed; consumers use attempt numbers and generations, not arrival order.
* Outbox and inbox tables need retention cleanup; that is not built yet.
* `traceparent` is stored in outbox rows so traces continue across the asynchronous hop.
* Publishing in batches and awaiting all confirms together was needed for throughput (see [PERFORMANCE_RESULTS.md](../PERFORMANCE_RESULTS.md)).

## Verification
`OutboxRelayTests`: a crash after sending but before marking causes a duplicate, never a loss; a failed publish leaves the row pending and succeeds later; two concurrent relays publish each message once. `EventPublishingTests`: events are accepted while the broker is unreachable. `AttemptResultsTests`: out-of-order results converge to the right state. Poison messages are dead-lettered by the quorum-queue delivery limit; that path has no dedicated test.
