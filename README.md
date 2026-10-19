<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/brand/relaygrid-wordmark-dark.svg">
  <img alt="RelayGrid" src="docs/assets/brand/relaygrid-wordmark-light.svg" width="184" height="40">
</picture>

# RelayGrid

**RelayGrid helps developers deliver, test and observe API integrations reliably, even when downstream services fail.**

> **Project status (2026-10-19): milestone M0.** The architecture and decision records are *proposed*. The visual direction is chosen (Switchboard, provisional). Local infrastructure runs and is verified. The first service (Webhook Service: endpoints and subscriptions) is built and tested. **Event delivery is not implemented yet**, and nothing is deployed. See [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md) for the truthful, per-feature status.

## The problem

Webhooks and asynchronous integrations fail in ordinary ways: receivers return 500s or time out, events are delivered twice, workers crash mid-job, queues back up, one tenant floods the system, and nobody can tell afterwards what happened. RelayGrid brings reliable delivery, durable job processing, traffic control, failure simulation and end-to-end tracing together in one platform. See [docs/PRODUCT_OVERVIEW.md](docs/PRODUCT_OVERVIEW.md).

## Planned capabilities

| Module | What it does |
|---|---|
| **HookRelay** | Endpoints, subscriptions, durable event acceptance with idempotency keys, signed delivery (Standard Webhooks), retries with exponential backoff and jitter, dead-lettering, replay |
| **TaskForge** | PostgreSQL-backed jobs with `SKIP LOCKED` claiming, leases with fencing tokens, crash recovery, heartbeats, graceful shutdown |
| **Gatekeeper** | Hashed API keys, tenant isolation, Redis token-bucket rate limits with standard headers, quotas, audit log |
| **APIForge** | Controlled failure simulator (status codes, delays, timeouts, fail-then-recover), signature verification, SSRF-safe outbound policy |
| **TracePilot** | OpenTelemetry traces across HTTP, outbox, RabbitMQ and delayed retries; metrics; structured logs |

## Planned technology

.NET 10 (LTS) · ASP.NET Core · YARP · EF Core 10 + Npgsql · PostgreSQL 18 · RabbitMQ 4 · Redis · OpenTelemetry · React + TypeScript + Vite · xUnit · Testcontainers · k6 · Docker Compose · GitHub Actions.
Every major choice has a reason recorded in [docs/DECISIONS.md](docs/DECISIONS.md).

## Architecture at a glance

Four backend services (Gateway with a Policy module, Webhook Service, Job Service, Simulator), a static React frontend, and one PostgreSQL server with a schema and role per service. Integration events travel through RabbitMQ using a transactional outbox; scheduling and recovery live in PostgreSQL. Delivery is **at-least-once**, never "exactly-once". Full design: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Local setup

Only the infrastructure exists so far. PostgreSQL, RabbitMQ and Redis run in Docker Compose (verified 2026-10-19). Prerequisites: Docker Desktop, .NET SDK 10.0.4xx, bash (Git Bash on Windows).

```bash
bash scripts/setup/init-env.sh
```

```bash
docker compose up -d
```

```bash
bash scripts/database/verify-isolation.sh
```

Details, ports and reset steps: [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

## Tests

120 automated tests pass as of 2026-10-20: 96 unit and 24 integration, run against a real PostgreSQL container. Docker must be running.

```bash
dotnet test
```

Results: [docs/TEST_RESULTS.md](docs/TEST_RESULTS.md) · strategy: [docs/TESTING_STRATEGY.md](docs/TESTING_STRATEGY.md).

## Deployment

Not deployed. Free-tier options and their limits (checked 2026-10-19) are in [docs/DEPLOYMENT_AND_COSTS.md](docs/DEPLOYMENT_AND_COSTS.md). No paid resources will be created without explicit approval.

## Documentation

Start at [docs/README.md](docs/README.md). Contributors and AI agents: read [docs/SESSION_HANDOFF.md](docs/SESSION_HANDOFF.md) first.

## Known limitations

Everything is unimplemented. Design-level limitations (no ordering guarantee, no owner accounts in the MVP, shared PostgreSQL failure domain) are listed in the architecture and security documents.

## Licence

Not chosen yet (open question Q4 in [docs/DECISIONS.md](docs/DECISIONS.md)).
