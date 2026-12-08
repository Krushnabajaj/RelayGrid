<p align="center">
  <img alt="RelayGrid" src="docs/assets/brand/relaygrid-logo-800w.png" width="360">
</p>

<p align="center">
  <strong>Webhook delivery, job processing and observability that keep working when the receiver doesn't.</strong>
</p>

<p align="center">
  <a href="https://github.com/Krushnabajaj/RelayGrid/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/Krushnabajaj/RelayGrid/actions/workflows/ci.yml/badge.svg"></a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4">
  <img alt="React 19" src="https://img.shields.io/badge/React-19-149ECA">
  <a href="LICENSE"><img alt="MIT licence" src="https://img.shields.io/badge/licence-MIT-green"></a>
</p>

![The guided demo: a receiver fails twice with 503, RelayGrid retries with backoff and the third signed attempt is accepted](docs/assets/screenshots/guided-demo.png)

## What it does

Sending a webhook is one HTTP request. Delivering it reliably is not: receivers time out, return 500s, or get the same event twice; workers crash mid-request; one busy tenant slows everyone down. RelayGrid handles that path end to end.

| Module | What it does |
|---|---|
| **HookRelay** | Endpoints and subscriptions, durable event acceptance with idempotency keys, Standard Webhooks signatures, retries with exponential backoff and jitter, dead-lettering, replay and cancel |
| **TaskForge** | PostgreSQL job queue with `FOR UPDATE SKIP LOCKED` claiming, leases with fencing tokens, crash recovery, heartbeats and graceful drain |
| **Gatekeeper** | YARP gateway with hashed API keys, tenant isolation, Redis token-bucket rate limits, quotas, sandbox tenants and an audit log |
| **APIForge** | A failure simulator to test against: status codes, delays, timeouts, flaky and fail-then-recover scenarios, with signature verification |
| **TracePilot** | OpenTelemetry traces from the API call through RabbitMQ to every attempt, plus metrics, structured logs and a Grafana dashboard |

## Screenshots

| Overview | Delivery timeline |
|---|---|
| ![Overview: events accepted, delivery success, first-attempt success and latency for the last 24 hours](docs/assets/screenshots/overview.png) | ![A delivery with every attempt, its status code, duration and trace id](docs/assets/screenshots/delivery.png) |
| **Failure Simulator** | **Landing page** |
| ![Creating a scenario that fails twice and then recovers](docs/assets/screenshots/simulator.png) | ![The RelayGrid landing page](docs/assets/screenshots/landing.png) |

## Quick start

You need Docker Desktop, the .NET 10 SDK, Node.js 20.16 or newer, and bash (Git Bash on Windows).

```bash
git clone https://github.com/Krushnabajaj/RelayGrid.git
cd RelayGrid
bash scripts/setup/init-env.sh
bash scripts/development/start-local.sh
```

Open **http://localhost:5100** and choose **Try the demo**. It creates a 24-hour sandbox tenant, points an endpoint at a simulated receiver that answers 503 twice, sends an event and shows each attempt live until the third one is accepted.

Also available once it is running:

* `start-local.sh --observability` adds Grafana at http://127.0.0.1:3000 with the *RelayGrid delivery overview* dashboard, traces in Tempo and logs in Loki.
* API explorers: http://localhost:5100/scalar for the Gateway, and :5101, :5102, :5103 for each service.
* `bash scripts/demo/webhook-service-tour.sh` walks through idempotency, a 409 conflict, SSRF protection and tenant isolation in the terminal.
* `bash scripts/development/stop-local.sh` stops the services. To run everything as containers instead, see [DEPLOYMENT.md](docs/DEPLOYMENT.md).

## Architecture

```mermaid
flowchart LR
  client["Client app or dashboard"] -->|"API key"| gw["Gateway<br/>auth, rate limits"]
  gw --> wh["Webhook Service"]
  gw --> sim["Failure Simulator"]
  wh -->|"transactional outbox"| mq[("RabbitMQ")]
  mq --> job["Job Service<br/>leased jobs"]
  job -->|"signed webhook"| recv["Receiver"]
  job -->|"attempt result"| mq
  gw --- redis[("Redis")]
  wh --- pg[("PostgreSQL<br/>schema per service")]
  job --- pg
  sim --- pg
  gw --- pg
```

Four services, one PostgreSQL server where each service owns its schema and role, and RabbitMQ in between. An event is committed together with its deliveries and outbox messages before the API answers 202, so a broker outage never loses an accepted event. Delivery is at-least-once, with a stable webhook id for receivers to deduplicate. The full design is in [ARCHITECTURE.md](docs/ARCHITECTURE.md), and the reasoning behind each major choice is in the [decision records](docs/adr/).

## Tests and performance

| Guarantee | Proven by |
|---|---|
| **0 accepted events lost**, with RabbitMQ down or a crash between publishing and marking | `EventPublishingTests`, `OutboxRelayTests` |
| **8 → 1**: 8 requests sent at once with one idempotency key create exactly 1 event and 1 outbox message | `EventsApiTests` |
| **1 trace per event**: the API call, the RabbitMQ publish, the Job Service consumer, the webhook attempt and the result share one trace id | `DeliveryPipelineTests` |
| **Relay lag cut from 28 s to 63 ms** (median) after k6 exposed one-at-a-time broker confirms | k6, fix 1 in [PERFORMANCE_RESULTS.md](docs/PERFORMANCE_RESULTS.md) |
| **59 ms p95** to durably accept an event at 100 events/s, 0 failed requests, default settings | k6 run 5 |
| **1,800 jobs raced by 6 workers**, each claimed exactly once; a worker that lost its lease is fenced out | `JobStoreTests` |
| **Every retry signed and verified**: 503, 503, 200 received by the simulator with 0 rejected signatures | `DeliveryPipelineTests` |

* **596 .NET tests** (400 unit, 196 integration) and **79 web tests**, run by GitHub Actions on every push.
* Integration tests use real PostgreSQL, RabbitMQ and Redis through Testcontainers, including end-to-end delivery to the real simulator over a socket.
* k6 load tests found four bottlenecks. Fixing them, with a higher per-endpoint concurrency limit for the test, cut the time to deliver 6,000 events from **116 s to 61 s** on one laptop; with default settings delivery keeps pace at 50 events/s. Method and numbers: [PERFORMANCE_RESULTS.md](docs/PERFORMANCE_RESULTS.md).

```bash
dotnet test --solution RelayGrid.slnx
```

```bash
cd src/Web && npm ci && npm test
```

Docker must be running for the integration tests.

## Tech stack

| Area | Technology |
|---|---|
| Services | .NET 10, ASP.NET Core minimal APIs, YARP, EF Core 10 with Npgsql |
| Data and messaging | PostgreSQL 18, RabbitMQ 4, Redis |
| Observability | OpenTelemetry, Grafana, Tempo, Loki, Prometheus |
| Dashboard | React 19, TypeScript, Vite, TanStack Query |
| Testing | xUnit v3, Testcontainers, Vitest, Testing Library, k6 |
| Tooling | Docker Compose, GitHub Actions |

## Project layout

```text
src/
  Gateway/            YARP edge: API keys, tenants, rate limits, serves the dashboard
  Services/           Webhook Service, Job Service, Failure Simulator, Policy module
  BuildingBlocks/     Shared contracts, messaging (outbox, inbox), security, observability
  Web/                React dashboard and landing page
tests/
  UnitTests/  IntegrationTests/  PerformanceTests/
infrastructure/       Compose files, Dockerfiles, Grafana dashboards
scripts/              Setup, local start and stop, database checks, demo tour
docs/                 Architecture, security, data model, testing, decision records
```

## Documentation

| Topic | Document |
|---|---|
| Design | [Architecture](docs/ARCHITECTURE.md), [data model](docs/DATA_MODEL.md), [service catalog](docs/SERVICE_CATALOG.md), [decision records](docs/adr/) |
| Security | [Security model](docs/SECURITY.md) |
| Running it | [Deployment](docs/DEPLOYMENT.md), [troubleshooting](docs/TROUBLESHOOTING.md) |
| Quality | [Testing strategy](docs/TESTING_STRATEGY.md), [test results](docs/TEST_RESULTS.md), [performance](docs/PERFORMANCE_RESULTS.md), [known limitations](docs/KNOWN_LIMITATIONS.md) |
| Dashboard | [Design system](docs/DESIGN_SYSTEM.md), [web app](src/Web/README.md) |
| History | [Changelog](docs/CHANGELOG.md) |

## Author

Built by **Krushna Bajaj**. [LinkedIn](https://www.linkedin.com/in/krushna-bajaj/) · [GitHub](https://github.com/Krushnabajaj) · [krushnabajaj12@gmail.com](mailto:krushnabajaj12@gmail.com)

Released under the [MIT licence](LICENSE).
