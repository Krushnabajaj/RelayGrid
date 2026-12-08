# Troubleshooting

Problems met while building and running RelayGrid, with their cause and fix.

| Symptom | Cause | Fix |
|---|---|---|
| `Cannot connect to the Docker daemon` or `failed to connect to the docker API` | Docker is installed but the engine is not running | Start Docker Desktop (or the Docker service) and wait for the engine |
| `ports are not available: ... 127.0.0.1:5432` | A locally installed PostgreSQL already listens on 5432 | RelayGrid uses host port **55432** (`POSTGRES_PORT` in `.env`) |
| In Git Bash on Windows, `docker compose exec ... sh /docker-entrypoint-initdb.d/...` fails with `can't open 'C:/Program Files/Git/docker-entrypoint-initdb.d/...'` | MSYS converts arguments that look like POSIX paths into Windows paths | Prefix the command with `MSYS_NO_PATHCONV=1` |
| A wrong PostgreSQL password still logs in when connecting to `127.0.0.1` *inside* the container | The image's `initdb` default trusts loopback TCP | Compose sets `POSTGRES_INITDB_ARGS=--auth-host=scram-sha-256`. This applies only on first initialisation, so run `docker compose down -v` once if your volume predates it |
| Bootstrap passwords don't match `.env` after regenerating it | Init scripts run only when the data volume is empty | Re-run the bootstrap (see [DEPLOYMENT.md](DEPLOYMENT.md#environment-variables)) or `docker compose down -v` |
| `dotnet ef migrations remove` tries to connect to `localhost:5432` | `migrations remove` checks the database | Design-time factories target `127.0.0.1:55432`. To drop an unapplied migration, delete its two files and restore the model snapshot with `git checkout` |
| Integration tests fail with `53300: remaining connection slots are reserved` | Each isolated test database has its own Npgsql pool, and idle connections linger | The test container runs with `max_connections=500`, and test connection strings use a 15 s idle lifetime |
| `bootstrap.sql failed … tuple concurrently updated` in tests | Two test classes ran the bootstrap (`ALTER ROLE … PASSWORD`) at the same time | `DatabaseFixture` serialises bootstrap runs |
| `SqlQuery<T>` fails with `column r.failed does not exist` or `required column 'p95ms'` | EF composes raw SQL results through the snake_case naming convention (`Failed` → `failed`, `P95Ms` → `p95ms`) | Alias raw SQL columns in snake_case exactly as the convention derives them |
| Build fails because a service's DLL is locked | Services started by `start-local.sh` hold their DLLs | Run `bash scripts/development/stop-local.sh` before building |
| A delivery stays `pending` | The Job Service is not running, or a `delivery.requested` message was lost | Start the Job Service. The pending sweep re-emits the request after 5 minutes (`Messaging:PendingSweep`) |
| Every web test fails on Node 25 or later with `localStorage` errors | Node's built-in `localStorage` hides jsdom's | `vite.config.ts` starts the test workers with `--no-experimental-webstorage` |
