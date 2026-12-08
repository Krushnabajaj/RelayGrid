# ADR-0005: Transactional outbox, idempotent inbox, at-least-once delivery

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Writing to the database and publishing to RabbitMQ are two systems; there is no shared transaction. Publishing after commit can lose the message on crash; publishing before commit can announce data that never committed.

## Options considered
1. Publish after commit, best effort: loses messages on crash.
2. Distributed transaction (2PC): not supported by RabbitMQ, operationally heavy.
3. **Transactional outbox** (write message rows in the business transaction; a relay publishes with publisher confirms) **plus an inbox** (consumer records processed message ids in the same transaction as its effects).
4. Library (MassTransit / Wolverine outbox): solid, but we want to understand and show the mechanism. Revisit if our implementation becomes a maintenance burden.

## Decision
Option 3, hand-written, small, and well tested.

## Consequences
* End-to-end semantics are **at-least-once**. Duplicates are expected and handled by the inbox and natural unique keys.
* Message order across the relay is not guaranteed; consumers use `attemptNumber`/versions, not arrival order.
* Outbox and inbox tables need retention cleanup.
* `traceparent` is stored in outbox rows so traces continue across the async hop.

## Verification
Tests: crash between publish and mark (simulated) → consumer sees duplicate → single effect; broker down for N seconds → events accepted, outbox drains after recovery; poison message → dead-letter queue.
