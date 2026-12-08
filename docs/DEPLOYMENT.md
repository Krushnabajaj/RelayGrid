# Running RelayGrid

RelayGrid runs on one machine with Docker: PostgreSQL, RabbitMQ and Redis in containers, and the four services either on the host or as containers. Everything binds to `127.0.0.1`.

## Prerequisites

| Tool | Version | Check |
|---|---|---|
| Docker with Compose (engine running) | 29.x | `docker info` |
| .NET SDK | 10.0.4xx (pinned by `global.json`) | `dotnet --version` |
| Node.js and npm (to build the dashboard) | 22 LTS or later | `node -v` |
| Bash and OpenSSL | any recent version (macOS, Linux, or Git Bash on Windows) | `bash --version` |

## Quick start

Create `.env` with random local passwords, the secrets key, the internal token and an ES256 identity key pair:

```bash
bash scripts/setup/init-env.sh
```

Start everything:

```bash
bash scripts/development/start-local.sh
```

The script starts the infrastructure, builds the solution and the dashboard, applies each service's migrations as that service's own database role, and starts the Webhook Service (5101), Job Service (5102), Failure Simulator (5103) and Gateway (5100). Logs go to `.local/logs/`.

Open **http://localhost:5100**. The Gateway serves the dashboard and the API from the same origin. Start with the guided demo: it creates a sandbox, registers an endpoint on the Simulator that fails twice, sends an event and shows each attempt as it happens.

| Option | Effect |
|---|---|
| `--observability` | Also starts Grafana, Tempo, Loki and Prometheus, and sends the services' traces, metrics and logs to them |
| `--no-web` | Skips the dashboard build; the Gateway serves only the API |

Stop the services (the infrastructure keeps running):

```bash
bash scripts/development/stop-local.sh
```

## What runs

| Component | Image or project | Address | Notes |
|---|---|---|---|
| PostgreSQL | `postgres:18.6-alpine` | `127.0.0.1:55432` | Port 55432 avoids clashing with a locally installed PostgreSQL. SCRAM password auth on all TCP connections. The first start runs `scripts/database/bootstrap.sql`, which creates the four schemas and roles. |
| RabbitMQ | `rabbitmq:4.3.6-management-alpine` | `127.0.0.1:5672`, UI http://127.0.0.1:15672 | Credentials in `.env` |
| Redis | `redis:8.2.2-alpine` | `127.0.0.1:6379` | `requirepass` from `.env`; AOF persistence |
| Gateway + dashboard | `src/Gateway/RelayGrid.Gateway` | http://localhost:5100 | API explorer at `/scalar` |
| Webhook Service | `src/Services/WebhookService/RelayGrid.WebhookService` | http://localhost:5101 | API explorer at `/scalar` |
| Job Service | `src/Services/JobProcessingService/RelayGrid.JobProcessingService` | http://localhost:5102 | API explorer at `/scalar` |
| Failure Simulator | `src/Services/FailureSimulator/RelayGrid.FailureSimulator` | http://localhost:5103 | API explorer at `/scalar` |

Check the schema and role isolation at any time:

```bash
bash scripts/database/verify-isolation.sh
```

Expected last line: `passed: 28  failed: 0`.

## Exploring the API

* **Dashboard:** http://localhost:5100.
* **API explorers (Development only):** http://localhost:5100/scalar for the Gateway (API keys, sandbox, policy, audit log); `:5101`, `:5102` and `:5103` for each service, with the development tenant pre-filled. Assets are served locally; Scalar's telemetry, AI and sharing features are switched off.
* **Narrated terminal tour:** `bash scripts/demo/webhook-service-tour.sh` registers endpoints, sends an event, retries it with the same idempotency key, triggers a 409, a blocked metadata URL and a cross-tenant 404, and explains each step. It only runs against localhost.
* **IDE request files:** `RelayGrid.WebhookService.http`, `RelayGrid.Gateway.http` and `RelayGrid.FailureSimulator.http` next to each project.

The service explorers, tour and request files call a service directly with the development tenant header, which only works in Development. Clients and the dashboard go through the Gateway with an API key.

## Observability

`start-local.sh --observability` starts the Compose profile `observability`: `grafana/otel-lgtm:0.37.0`, a single container with an OpenTelemetry collector, Prometheus, Tempo, Loki and Grafana. It sets `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` and a 10 s metric interval for the services.

| | Address |
|---|---|
| Grafana (anonymous admin, this machine only) | http://127.0.0.1:3000, dashboard *RelayGrid delivery overview* |
| OTLP gRPC / HTTP | `127.0.0.1:4317` / `127.0.0.1:4318` |

* **Traces:** *Explore → Tempo*, search by service name (`gateway`, `webhook-service`, `job-service`, `simulator`). One event is one trace across all four services.
* **Logs:** *Explore → Loki*.
* **Dashboard:** provisioned from `infrastructure/monitoring/dashboards/`. Edit the JSON there; changes made in the UI are not saved to the repository.
* **Privacy:** Grafana's usage reporting, update checks, news feed, external snapshots and plugin pre-install are switched off in `docker-compose.yml`.
* **Data:** kept in the `relaygrid_lgtmdata` volume.

## Running the services as containers

`infrastructure/docker/service.Dockerfile` builds the Webhook Service, Job Service and Simulator. `infrastructure/docker/gateway.Dockerfile` builds the Gateway together with the dashboard, using a pinned Node stage. All images run Release builds on `aspnet:10.0.13` as the image's non-root `app` user, and a BuildKit cache mount keeps NuGet packages between builds. The Compose profile `app` (`infrastructure/compose/app.yml`) runs each service's migrations as a one-off container, then starts the services on the same ports as the host workflow, so stop the host services first:

```bash
bash scripts/development/stop-local.sh
```

```bash
docker compose -f docker-compose.yml -f infrastructure/compose/app.yml --profile app up -d --build --wait
```

With telemetry, add the profile and point the containers at the collector by its Compose name:

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://observability:4317 docker compose -f docker-compose.yml -f infrastructure/compose/app.yml --profile app --profile observability up -d --build --wait
```

Inside Compose, the Simulator's hook URLs use its service name (`http://simulator:8080`). The containers run in the Development environment, so the API explorers and the development tenant header are available, as on the host. Stop them with the same files and profiles, using `down`.

## Running one service by hand

Each service reads its connection string from `appsettings.Development.json` (no password in the file) and its password and keys from the environment. Load `.env` into the shell first:

```bash
set -a; . ./.env; set +a
```

Apply migrations as the service's own role, then run it:

```bash
dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService -- migrate
```

```bash
dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService
```

## Environment variables

All local settings live in `.env` (git-ignored), generated from `.env.example`. `init-env.sh` refuses to overwrite an existing `.env` unless you pass `--force`, and `--add-missing` adds keys introduced later without touching the rest (`start-local.sh` runs it). PostgreSQL applies the bootstrap passwords only when its volume is first created, so after regenerating `.env` either recreate the volumes or re-run the idempotent bootstrap against the running container:

```bash
docker compose exec -T postgres sh /docker-entrypoint-initdb.d/01-bootstrap.sh
```

## Migrations

Each service owns its migrations (`Infrastructure/Migrations`) and applies them with `-- migrate` as its own database role, never implicitly at start-up. The history table lives in the service's schema (for example `webhooks.__ef_migrations_history`). To add one:

```bash
dotnet ef migrations add <Name> --project src/Services/WebhookService/RelayGrid.WebhookService --output-dir Infrastructure/Migrations
```

`dotnet ef` comes from the repository tool manifest (`dotnet tool restore`).

## Stop and reset

Stop the infrastructure, keeping data:

```bash
docker compose down
```

Delete all local RelayGrid data (volumes `relaygrid_pgdata`, `relaygrid_rabbitdata`, `relaygrid_redisdata`, and `relaygrid_lgtmdata` if the observability profile ran):

```bash
docker compose down -v
```

## Hosting elsewhere

The container images are the unit of deployment: four services, one PostgreSQL server, RabbitMQ and Redis. A hosted setup would run the images with `ASPNETCORE_ENVIRONMENT=Production` (which refuses the development tenant header), supply the same settings through the platform's secret store, run each `migrate` container before its service, expose only the Gateway, and point `OTEL_EXPORTER_OTLP_ENDPOINT` at a telemetry backend. There is no production configuration or infrastructure-as-code in the repository.
