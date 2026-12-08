# Deployment

Local development and public deployment are documented separately. **Public deployment: not started** (hosting option pending, see [DEPLOYMENT_AND_COSTS.md](DEPLOYMENT_AND_COSTS.md), Q2).

## Local development (verified 2026-10-19 on Windows 11 + Docker Desktop 29.8.2)

### Prerequisites

| Tool | Version | Check |
|---|---|---|
| Docker Desktop (engine running) | 29.x | `docker info` |
| .NET SDK | 10.0.4xx (pinned by `global.json`) | `dotnet --version` → `10.0.402` |
| Bash | Git Bash on Windows, any bash on macOS/Linux | `bash --version` |
| Node.js | 24 LTS (needed from M5) | `node -v` |

### First run

```bash
bash scripts/setup/init-env.sh
```

```bash
docker compose up -d
```

```bash
docker compose ps
```

All three services should show `(healthy)` within about 30 seconds. On the **first** start, PostgreSQL runs `scripts/database/bootstrap.sql`, which creates the four schemas and roles (ADR-0003).

Verify the schema and role isolation:

```bash
bash scripts/database/verify-isolation.sh
```

Expected last line: `passed: 28  failed: 0`.

### What runs

| Service | Image (pinned) | Host address | Notes |
|---|---|---|---|
| PostgreSQL | `postgres:18.6-alpine` | `127.0.0.1:55432` | Port 55432, not 5432, to avoid clashing with a locally installed PostgreSQL. SCRAM password auth on all TCP connections. |
| RabbitMQ | `rabbitmq:4.3.6-management-alpine` | `127.0.0.1:5672`, UI `http://127.0.0.1:15672` | Credentials in `.env` |
| Redis | `redis:8.2.2-alpine` | `127.0.0.1:6379` | `requirepass` from `.env`; AOF persistence |

Connection strings for services (used from M1), with passwords from `.env`:

```
Host=127.0.0.1;Port=55432;Database=relaygrid;Username=rg_webhooks;Password=<RG_WEBHOOKS_DB_PASSWORD>
```

### Environment variables

All live in `.env` (git-ignored), generated from `.env.example`. `init-env.sh` refuses to overwrite an existing `.env` unless you pass `--force`. If you regenerate it, recreate the volumes as well, because PostgreSQL only applies the bootstrap passwords on first initialisation. You can also re-run the bootstrap against the running container (it is idempotent):

```bash
MSYS_NO_PATHCONV=1 docker compose exec -T postgres sh /docker-entrypoint-initdb.d/01-bootstrap.sh
```

### Stop / reset

Stop, keeping data:

```bash
docker compose down
```

Delete **all local RelayGrid data** (volumes `relaygrid_pgdata`, `relaygrid_rabbitdata`, `relaygrid_redisdata`, and `relaygrid_lgtmdata` if the observability profile ran):

```bash
docker compose down -v
```

### Run the Webhook Service (verified 2026-10-20)

The service reads `ConnectionStrings:Webhooks` from `appsettings.Development.json` (no password in the file) and takes the password from `RG_WEBHOOKS_DB_PASSWORD`. Loading `.env` into the shell provides it.

```bash
set -a; . ./.env; set +a
```

Apply migrations, as `rg_webhooks`, as a separate step:

```bash
dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService -- migrate
```

Start the service on http://localhost:5101:

```bash
dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService
```

Try it. The tenant header is a development-only shortcut until the Gateway exists:

```bash
curl -s -X POST http://localhost:5101/v1/endpoints -H "X-RelayGrid-Dev-Tenant: 0199f6a0-0000-7000-8000-000000000001" -H "Content-Type: application/json" -d '{"url":"http://localhost:5102/health/live"}'
```

### Explore it (Development only, verified 2026-10-20)

* **API explorer:** http://localhost:5101/scalar. It lists every endpoint with a *Test Request* button and pre-fills the dev tenant id `0199f6a0-0000-7000-8000-000000000001`. Its scripts are served by the service itself. Scalar's telemetry, AI agent, MCP and developer-tools (share/deploy) features are disabled in `Program.cs`, so the page never contacts the internet. The browser network log showed only `localhost:5101`.
* **Narrated tour:**

```bash
bash scripts/demo/webhook-service-tour.sh
```

  It refuses to run against anything but localhost.
* **IDE request file:** `src/Services/WebhookService/RelayGrid.WebhookService/RelayGrid.WebhookService.http`.

### Run the whole local stack (verified 2026-10-20)

One command starts the infrastructure, applies each service's migrations, builds the dashboard, and starts the Webhook Service (5101), Job Service (5102), Failure Simulator (5103) and Gateway (5100) on the host. Logs go to `.local/logs/`. Then open **http://localhost:5100**: the Gateway serves the dashboard and the API. `--no-web` skips the dashboard build (it needs npm).

```bash
bash scripts/development/start-local.sh
```

Add `--observability` to also start Grafana and send the services' traces, metrics and logs to it:

```bash
bash scripts/development/start-local.sh --observability
```

Stop the services (the infrastructure keeps running):

```bash
bash scripts/development/stop-local.sh
```

### Observability (verified 2026-10-20)

The Compose profile `observability` runs `grafana/otel-lgtm:0.37.0`, a single container with an OpenTelemetry collector, Prometheus, Tempo, Loki and Grafana.

| | Address |
|---|---|
| Grafana (anonymous admin, this machine only) | http://127.0.0.1:3000; dashboard *RelayGrid → RelayGrid — Delivery overview* |
| OTLP gRPC / HTTP | `127.0.0.1:4317` / `127.0.0.1:4318` |

* **Exports:** services export only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. `start-local.sh --observability` sets it to `http://localhost:4317`, with metrics every 10 s.
* **Privacy:** Grafana's usage reporting, update checks, news feed, feedback links, external snapshots and plugin pre-install are switched off in `docker-compose.yml`. The image's start script otherwise downloads `grafana-llm-app` from the internet. Checked: no app plugins installed, settings present in the Grafana process.
* **Dashboard:** provisioned from `infrastructure/monitoring/dashboards/`. Edit the JSON there; changes in the UI are not saved to the repository.
* **Explore:** traces in *Explore → Tempo* (search by service name `webhook-service` or `job-service`) and logs in *Explore → Loki*.
* **Data:** kept in the `relaygrid_lgtmdata` volume.

### Run the services as containers (verified 2026-10-20)

`infrastructure/docker/service.Dockerfile` builds the Webhook Service, Job Service and Simulator. `infrastructure/docker/gateway.Dockerfile` builds the Gateway together with the dashboard, using a pinned Node stage. All run Release builds on `aspnet:10.0.13` as the image's non-root `app` user. The Compose profile `app` (`infrastructure/compose/app.yml`) runs each service's migrations as a one-off container, then the services on the same ports as the host workflow, so stop the `start-local.sh` services first. Inside Compose, the Simulator's hook URLs use its service name (`http://simulator:8080`).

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

Checked on 2026-10-20:

* all four migrate containers exited 0;
* the services run as `uid=1654(app)`;
* in the browser at http://localhost:5100 (served by the Gateway container), a fresh sandbox's guided demo delivered to `http://simulator:8080`: 503, 503, 200, all signatures valid;
* traces from the containers arrive in Tempo as one trace across all four services.

The .NET images are about 357 MB. The first build downloads the SDK image and NuGet packages; a BuildKit cache mount keeps the packages for later builds. Stop with the same files and profiles, using `down`.

The containers run in the **Development** environment (dev tenant header, API explorer) because they are a local demo; production configuration is part of the public deployment below.

### Migrations

Each service owns its migrations (`Infrastructure/Migrations`) and applies them with `-- migrate` as its own database role, never implicitly at start-up. The history table lives in the service's schema (`webhooks.__ef_migrations_history`). To add one:

```bash
dotnet ef migrations add <Name> --project src/Services/WebhookService/RelayGrid.WebhookService --output-dir Infrastructure/Migrations
```

`dotnet ef` comes from the repository tool manifest (`dotnet tool restore`).

## Public deployment

To be written in M7 after the hosting decision. It will cover exact provisioning steps, environment variables, migration order, health checks, rollback and teardown.
