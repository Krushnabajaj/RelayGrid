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

Delete **all local RelayGrid data** (volumes `relaygrid_pgdata`, `relaygrid_rabbitdata`, `relaygrid_redisdata`):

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
curl -s -X POST http://localhost:5101/v1/endpoints -H "X-RelayGrid-Dev-Tenant: 0199f6a0-0000-7000-8000-000000000001" -H "Content-Type: application/json" -d '{"url":"https://api.example.com/hooks"}'
```

### Explore it (Development only, verified 2026-10-20)

* **API explorer:** http://localhost:5101/scalar. It lists every endpoint with a *Test Request* button and pre-fills the dev tenant id `0199f6a0-0000-7000-8000-000000000001`. Its scripts are served by the service itself. Scalar's telemetry, AI agent, MCP and developer-tools (share/deploy) features are disabled in `Program.cs`, so the page never contacts the internet. The browser network log showed only `localhost:5101`.
* **Narrated tour:**

```bash
bash scripts/demo/webhook-service-tour.sh
```

  It refuses to run against anything but localhost.
* **IDE request file:** `src/Services/WebhookService/RelayGrid.WebhookService/RelayGrid.WebhookService.http`.

### Migrations

Each service owns its migrations (`Infrastructure/Migrations`) and applies them with `-- migrate` as its own database role, never implicitly at start-up. The history table lives in the service's schema (`webhooks.__ef_migrations_history`). To add one:

```bash
dotnet ef migrations add <Name> --project src/Services/WebhookService/RelayGrid.WebhookService --output-dir Infrastructure/Migrations
```

`dotnet ef` comes from the repository tool manifest (`dotnet tool restore`).

## Public deployment

To be written in M7 after the hosting decision. It will cover exact provisioning steps, environment variables, migration order, health checks, rollback and teardown.
