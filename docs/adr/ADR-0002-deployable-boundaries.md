# ADR-0002: Four backend deployables; Policy and Observability start as modules

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
The brief proposes seven components (Gateway, Webhook, Job, Policy, Observability, Simulator, Frontend) and explicitly forbids splitting services merely to increase their number. Free hosting can support only a small number of always-on processes.

## Options considered
1. **Seven deployables.** Maximum separation; each needs hosting, health checks, CI and contracts. Policy adds a network hop to every request; Observability has no data to own.
2. **Modular monolith (one deployable).** Simplest to operate, but it would not demonstrate inter-service messaging, partial failure or independent scaling, which are learning goals.
3. **Four backend deployables** (gateway incl. Policy module, webhook-service, job-service, simulator) + static web.

## Decision
Option 3. Additionally, a consolidated `AllInOne` host can run the same four modules in one process for constrained free hosting (ARCHITECTURE.md §14).

## Rationale
Each deployable has a distinct runtime profile and a reason to fail or scale independently:
* gateway: public, request-bound, CPU-light, latency-critical;
* webhook-service: request-bound API plus outbox relay, owns the core domain data;
* job-service: long-running outbound I/O, must survive restarts, scaled by backlog;
* simulator: receives traffic from the worker and must be isolated from code that holds tenant secrets.

Policy is called on every request; an in-process module avoids a network hop and a failure mode. It is still a separate project with its own schema, so extraction later is mechanical. Extraction triggers: a second consumer of policy data, or a need for an independent release cadence.

## Consequences
* Cross-service integration tests and message contract tests are required from M1.
* The Gateway carries two responsibilities (edge and policy). That is acceptable while Policy is small.
* We must maintain the `AllInOne` host composition if Option B hosting is chosen.

## Verification
Each service starts, passes readiness and can be restarted independently in Docker Compose; E2E test passes with services restarted mid-run.
