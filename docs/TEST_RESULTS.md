# Test Results

Actual results only. Each run records date, environment, command and outcome, including failures.

## 2026-10-19 · M0 infrastructure verification

**Environment:** Windows 11 Home 10.0.26200, Docker Desktop 29.8.2 (WSL2 Linux engine), Git Bash; images `postgres:18.6-alpine`, `rabbitmq:4.3.6-management-alpine`, `redis:8.2.2-alpine`.

| Check | Command | Result |
|---|---|---|
| Compose file is valid | `docker compose config --quiet` | Pass |
| Pinned image tags exist | `docker compose pull` | Pass (all three pulled) |
| All services healthy | `docker compose up -d` then `docker compose ps` | Pass after one fix (see below): postgres, rabbitmq and redis `(healthy)` |
| Schema/role isolation (ADR-0003) | `bash scripts/database/verify-isolation.sh` | **Pass, 28/28**: own-schema write (4), cross-schema read denied (12), create in `public` denied (4), create schema denied (4), wrong password rejected (4) |
| Bootstrap is idempotent | re-run `01-bootstrap.sh` against the initialised database | Pass (exit 0; "already exists, skipping" notices; isolation still 24/24 at that point) |
| Redis requires auth | `redis-cli ping` without password | Pass (`NOAUTH Authentication required`) |
| RabbitMQ credentials | `rabbitmqctl authenticate_user` | Pass (`Success`) |
| SDK pin | `dotnet --version` in repo root | Pass (`10.0.402`) |

### Failures found and fixed during the run

1. **Port 5432 already in use** by a locally installed PostgreSQL. Changed the default host port to 55432.
2. **Wrong password accepted** for loopback TCP inside the container (the image's `initdb` default is `trust` for 127.0.0.1). Added `POSTGRES_INITDB_ARGS=--auth-host=scram-sha-256`, recreated the stack's volumes, and added wrong-password checks to the script. Re-run: 28/28.

### Not covered yet

* No application code, unit tests or integration tests exist.
* The isolation check is a shell smoke test; M1 adds a Testcontainers integration test for the same rules.
* No check from a non-Windows machine or a clean clone yet.
