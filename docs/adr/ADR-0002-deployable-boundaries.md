# ADR-0002: Four backend deployables; Policy and Observability start as modules

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
The system has seven natural components: Gateway, Webhook, Job, Policy, Observability, Simulator and Frontend. Splitting services only to raise their number adds hosting, health checks, CI and contracts without benefit, and small hosting plans support only a few always-on processes.

## Options considered
1. **Seven deployables.** Maximum separation; each needs hosting, health checks, CI and contracts. Policy adds a network hop to every request; Observability has no data to own.
2. **Modular monolith (one deployable).** Simplest to operate, but it would not show inter-service messaging, partial failure or independent scaling.
3. **Four backend deployables** (gateway including the Policy module, webhook-service, job-service, simulator) plus a static dashboard.

## Decision
Option 3. A consolidated host that runs all four modules in one process was considered for small hosting plans; it is not built.

## Rationale
Each deployable has a distinct runtime profile and a reason to fail or scale independently:
* gateway: public, request-bound, CPU-light, latency-critical;
* webhook-service: request-bound API plus outbox relay, owns the core domain data;
* job-service: long-running outbound I/O, must survive restarts, scaled by backlog;
* simulator: receives traffic from the worker and must be isolated from code that holds tenant secrets.

Policy is called on every request; an in-process module avoids a network hop and a failure mode. It is still a separate project with its own schema, so extracting it later is mechanical. Extraction triggers: a second consumer of policy data, or a need for an independent release cadence.

## Consequences
* Cross-service behaviour needs tests that run the real hosts together, over a real broker.
* The Gateway carries two responsibilities (edge and policy). That is acceptable while Policy is small.
* The dashboard is served by the Gateway, so it needs no separate host and no CORS.

## Verification
Each service has its own project, Dockerfile target and container in the `app` Compose profile, and passes readiness on its own. End-to-end tests (`DeliveryPipelineTests`) run the Webhook Service, Job Service and Simulator hosts together.
