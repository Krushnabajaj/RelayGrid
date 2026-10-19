# Troubleshooting

Problems actually encountered, with their cause and fix. Add an entry whenever something costs more than a few minutes.

| Symptom | Cause | Fix | Seen |
|---|---|---|---|
| `failed to connect to the docker API at npipe:////./pipe/dockerDesktopLinuxEngine` | Docker Desktop installed but not running | Start Docker Desktop (per-user install: `%LOCALAPPDATA%\Programs\DockerDesktop\Docker Desktop.exe`) and wait for the engine | 2026-10-19 |
| `ports are not available: ... 127.0.0.1:5432 ... access a socket in a way forbidden` | A locally installed PostgreSQL already listens on 5432 | RelayGrid uses host port **55432** (`POSTGRES_PORT` in `.env`) | 2026-10-19 |
| In Git Bash, `docker compose exec ... sh /docker-entrypoint-initdb.d/...` fails with `can't open 'C:/Program Files/Git/docker-entrypoint-initdb.d/...'` | MSYS converts arguments that look like POSIX paths into Windows paths | Prefix the command with `MSYS_NO_PATHCONV=1` | 2026-10-19 |
| A wrong PostgreSQL password still logs in when connecting to `127.0.0.1` *inside* the container | The image's `initdb` default trusts loopback TCP | Compose sets `POSTGRES_INITDB_ARGS=--auth-host=scram-sha-256`. This only applies on first initialisation, so run `docker compose down -v` once if your volume predates the change | 2026-10-19 |
| Bootstrap passwords don't match `.env` after regenerating it | Init scripts run only when the data volume is empty | Re-run the bootstrap (see DEPLOYMENT.md) or `docker compose down -v` | — |
| `dotnet ef migrations remove` tries to connect to `localhost:5432` | `migrations remove` checks the database. The design-time factory used to default to port 5432, the owner's own PostgreSQL | Design-time factories now target `127.0.0.1:55432`. Prefer deleting an unapplied migration's two files by hand and `git checkout` the snapshot | 2026-10-20 |
| Integration tests fail with `53300: remaining connection slots are reserved` | Each isolated test database has its own Npgsql pool; idle connections linger | The test container runs with `max_connections=500`, and test connection strings use a 15 s idle lifetime | 2026-10-20 |
| `bootstrap.sql failed … tuple concurrently updated` in tests | Two test classes ran the bootstrap (`ALTER ROLE … PASSWORD`) at the same time | `DatabaseFixture` serialises bootstrap runs | 2026-10-20 |
| `SqlQuery<T>` fails with `column r.failed does not exist` or `required column 'p95ms'` | EF composes raw SQL results through the snake_case naming convention (`Failed` → `failed`, `P95Ms` → `p95ms`) | Alias raw SQL columns in snake_case exactly as the convention derives them | 2026-10-20 |
| Build fails: file locked by `RelayGrid.WebhookService` / `RelayGrid.JobProcessingService` | Services started by `start-local.sh` hold their DLLs | `bash scripts/development/stop-local.sh` before building | 2026-10-20 |
| A delivery stays `pending` | Job Service not running, or a lost `delivery.requested` message | Start the Job Service. The pending sweep re-emits after 5 min (`Messaging:PendingSweep`) | — |
