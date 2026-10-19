# Troubleshooting

Problems actually encountered, with their cause and fix. Add an entry whenever something costs more than a few minutes.

| Symptom | Cause | Fix | Seen |
|---|---|---|---|
| `failed to connect to the docker API at npipe:////./pipe/dockerDesktopLinuxEngine` | Docker Desktop installed but not running | Start Docker Desktop (per-user install: `%LOCALAPPDATA%\Programs\DockerDesktop\Docker Desktop.exe`) and wait for the engine | 2026-10-19 |
| `ports are not available: ... 127.0.0.1:5432 ... access a socket in a way forbidden` | A locally installed PostgreSQL already listens on 5432 | RelayGrid uses host port **55432** (`POSTGRES_PORT` in `.env`) | 2026-10-19 |
| In Git Bash, `docker compose exec ... sh /docker-entrypoint-initdb.d/...` fails with `can't open 'C:/Program Files/Git/docker-entrypoint-initdb.d/...'` | MSYS converts arguments that look like POSIX paths into Windows paths | Prefix the command with `MSYS_NO_PATHCONV=1` | 2026-10-19 |
| A wrong PostgreSQL password still logs in when connecting to `127.0.0.1` *inside* the container | The image's `initdb` default trusts loopback TCP | Compose sets `POSTGRES_INITDB_ARGS=--auth-host=scram-sha-256`. This only applies on first initialisation, so run `docker compose down -v` once if your volume predates the change | 2026-10-19 |
| Bootstrap passwords don't match `.env` after regenerating it | Init scripts run only when the data volume is empty | Re-run the bootstrap (see DEPLOYMENT.md) or `docker compose down -v` | — |
