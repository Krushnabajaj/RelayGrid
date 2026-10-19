<p align="center">
  <img alt="RelayGrid logo" src="docs/assets/brand/relaygrid-logo-800w.png" width="400" height="202">
</p>

# RelayGrid

**RelayGrid helps developers deliver, test and observe API integrations reliably, even when downstream services fail.**

> **Project status (2026-10-20): the core delivery pipeline works end to end.** Events are accepted durably, published through a transactional outbox to RabbitMQ, executed as leased jobs, delivered with Standard Webhooks signatures through an SSRF guard, retried with jittered backoff, dead-lettered and replayable, all covered by 248 automated tests. The Gateway (API keys, rate limits), the Failure Simulator and the web dashboard are being built in parallel and are not merged yet. Nothing is deployed: by design everything runs on your machine. See [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md) for the truthful, per-feature status.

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

One command starts everything that exists in this checkout (infrastructure, migrations, services; logs in `.local/logs`):

```bash
bash scripts/setup/init-env.sh
```

```bash
bash scripts/development/start-local.sh
```

Stop the services with `bash scripts/development/stop-local.sh`. Step-by-step instructions follow.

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

### See it working (local only)

With the Webhook Service running (see DEPLOYMENT.md):

* **Interactive API explorer:** open http://localhost:5101/scalar. Every endpoint is listed; press *Test Request* to send real requests. The tenant header is pre-filled. Assets are served by the service itself, and Scalar's telemetry, AI and sharing features are switched off.
* **Narrated terminal tour:** `bash scripts/demo/webhook-service-tour.sh` registers endpoints, sends an event, retries it with the same idempotency key, triggers a 409, a blocked metadata URL and a cross-tenant 404, and explains each step.
* **Request file for your IDE:** [RelayGrid.WebhookService.http](src/Services/WebhookService/RelayGrid.WebhookService/RelayGrid.WebhookService.http) (VS Code REST Client, Visual Studio, Rider).

The recruiter-facing demo (a failing webhook retried and recovering on a dashboard timeline) arrives with the worker, simulator and dashboard milestones.

## Tests

248 automated tests pass as of 2026-10-20: 172 unit and 76 integration, run against real PostgreSQL and RabbitMQ containers, including end-to-end delivery scenarios over a real socket. Docker must be running.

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
