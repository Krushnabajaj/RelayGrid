<p align="center">
  <img alt="RelayGrid logo" src="docs/assets/brand/relaygrid-logo-800w.png" width="400" height="202">
</p>

# RelayGrid

**RelayGrid helps developers deliver, test and observe API integrations reliably, even when downstream services fail.**

> **Project status (2026-12-08): the core delivery pipeline works end to end.** Events are accepted durably, published through a transactional outbox to RabbitMQ, executed as leased jobs, delivered with Standard Webhooks signatures through an SSRF guard, retried with jittered backoff, dead-lettered and replayable, all covered by 596 .NET and 79 web tests. A Gateway authenticates API keys, applies Redis rate limits and forwards a signed identity to each service; a Failure Simulator makes receivers fail on purpose; and a dashboard with a guided demo shows a webhook failing and recovering. Every hop is traced with OpenTelemetry and viewable in a local Grafana, and a k6 baseline found and fixed four throughput bottlenecks ([docs/PERFORMANCE_RESULTS.md](docs/PERFORMANCE_RESULTS.md)). Nothing is deployed: by design everything runs on your machine. See [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md) for the truthful, per-feature status.

## The problem

Webhooks and asynchronous integrations fail in ordinary ways: receivers return 500s or time out, events are delivered twice, workers crash mid-job, queues back up, one tenant floods the system, and nobody can tell afterwards what happened. RelayGrid brings reliable delivery, durable job processing, traffic control, failure simulation and end-to-end tracing together in one platform. See [docs/PRODUCT_OVERVIEW.md](docs/PRODUCT_OVERVIEW.md).

## Capabilities

| Module | What it does |
|---|---|
| **HookRelay** | Endpoints, subscriptions, durable event acceptance with idempotency keys, signed delivery (Standard Webhooks), retries with exponential backoff and jitter, dead-lettering, replay |
| **TaskForge** | PostgreSQL-backed jobs with `SKIP LOCKED` claiming, leases with fencing tokens, crash recovery, heartbeats, graceful shutdown |
| **Gatekeeper** | Hashed API keys, tenant isolation, Redis token-bucket rate limits with standard headers, quotas, audit log |
| **APIForge** | Controlled failure simulator (status codes, delays, timeouts, fail-then-recover), signature verification, SSRF-safe outbound policy |
| **TracePilot** | OpenTelemetry traces across HTTP, outbox, RabbitMQ and delayed retries; metrics; structured logs |

## Technology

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

Add `--observability` to also start Grafana on http://127.0.0.1:3000 with a RelayGrid dashboard, traces and logs. Stop the services with `bash scripts/development/stop-local.sh`. To run the services as containers instead, see "Run the services as containers" in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

Prerequisites: Docker Desktop, .NET SDK 10.0.4xx, bash (Git Bash on Windows). The infrastructure alone, step by step:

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

After `start-local.sh`, open **http://localhost:5100**: the dashboard and the API, both through the Gateway.

* **Guided demo:** *Try the demo* → *Run the demo*. It creates a 24-hour sandbox tenant, registers an endpoint, makes a Failure Simulator scenario answer 503 twice, sends an event, and shows the attempts live: retried with backoff, signed every time, accepted on the third try. The Simulator's own report confirms every signature was valid.
* **Dashboard:** events, endpoints (signing secret shown once, rotation), deliveries with the attempt timeline, replay and cancel, jobs and workers, observability, Simulator scenarios.
* **Gateway API explorer:** http://localhost:5100/scalar (API keys, sandbox, policy, audit log).
* **Service API explorer:** http://localhost:5101/scalar (each service also has one: :5102, :5103). Every endpoint is listed; press *Test Request* to send real requests. The tenant header is pre-filled. Assets are served by the service itself, and Scalar's telemetry, AI and sharing features are switched off.
* **Narrated terminal tour:** `bash scripts/demo/webhook-service-tour.sh` registers endpoints, sends an event, retries it with the same idempotency key, triggers a 409, a blocked metadata URL and a cross-tenant 404, and explains each step. Its webhooks go to a receiver on this machine and arrive signed within about 100 ms.
* **Live graphs and traces:** with `--observability`, open Grafana at http://127.0.0.1:3000. The *RelayGrid — Delivery overview* dashboard shows attempt rates, latency, claim lag and messaging. *Explore → Tempo* shows one event as one trace from the API call through RabbitMQ to the delivery.
* **Request file for your IDE:** [RelayGrid.WebhookService.http](src/Services/WebhookService/RelayGrid.WebhookService/RelayGrid.WebhookService.http) (VS Code REST Client, Visual Studio, Rider).

The service explorers, tour and request file call a service directly with the development tenant header, which only works in Development. Clients and the dashboard go through the Gateway with an API key.

## Tests

596 .NET tests (400 unit, 196 integration) and 79 web tests pass as of 2026-12-08, and GitHub Actions runs them on every push. The integration tests run against real PostgreSQL, RabbitMQ and Redis containers, including end-to-end delivery to the real Failure Simulator over a socket. Docker must be running. Load tests run k6 in a container; see [docs/PERFORMANCE_RESULTS.md](docs/PERFORMANCE_RESULTS.md).

```bash
dotnet test
```

Results: [docs/TEST_RESULTS.md](docs/TEST_RESULTS.md) · strategy: [docs/TESTING_STRATEGY.md](docs/TESTING_STRATEGY.md).

## Deployment

Not deployed. Free-tier options and their limits (checked 2026-10-19) are in [docs/DEPLOYMENT_AND_COSTS.md](docs/DEPLOYMENT_AND_COSTS.md). No paid resources will be created without explicit approval.

## Documentation

Start at [docs/README.md](docs/README.md). Contributors and AI agents: read [docs/SESSION_HANDOFF.md](docs/SESSION_HANDOFF.md) first.

## Known limitations

The per-feature status, including what is not built yet, is in [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md). Design-level limitations (no ordering guarantee, no owner accounts in the MVP, shared PostgreSQL failure domain) are listed in the architecture and security documents.

## Licence

[MIT](LICENSE).
