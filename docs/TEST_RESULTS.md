# Test Results

Actual results only. Each run records date, environment, command and outcome, including failures.

## 2026-10-20 · RG-011 Event acceptance

**Environment:** as for RG-010 below.

| Suite | Command | Result |
|---|---|---|
| All tests | `dotnet test` | **174/174 pass** (128 unit, 46 integration) |
| New unit tests | `DeliveryLifecycleTests` | All 12 allowed transitions accepted; the other 24 of the 36 state pairs rejected; replay resets attempts and bumps generation; derived event status for 9 delivery mixes; idempotency key rules; request hash ignores whitespace but not values, key order or type; payload kept verbatim |
| New integration tests | `EventsApiTests`, `DatabaseOutageTests` | Fan-out to exact + `*` + both (once) and not to disabled or other-type endpoints; one outbox message per delivery; no-subscriber events; verbatim payload; replay with `Idempotent-Replayed`; 409 on key reuse; 8 concurrent same-key requests → 1 event, 1 outbox row; same key in two tenants → two events; 7 validation cases; 256 KB vs 16 KB limits; paging + type filter; cross-tenant 404; unreachable DB → 503 + `Retry-After: 5`, ready 503, live 200 |
| Manual: API explorer | open `/scalar`, send `POST /v1/endpoints` | 201 Created. Browser resource hosts: only `localhost:5101`. Telemetry, AI and MCP UI absent |
| Manual: demo tour | `bash scripts/demo/webhook-service-tour.sh` | All 7 steps behave as narrated (201, 202, replayed 202, 409, 200 with 2 pending deliveries, 400 metadata URL, 404 other tenant) |

**Failures found and fixed:** a compile error from xunit v3 `TheoryDataRow` indexing; `SchemaOwnershipTests` still expected the RG-010 table list; the tour script printed headers and bodies twice (awk case-insensitive match).

## 2026-10-20 · RG-010 Webhook Service endpoints and subscriptions

**Environment:** Windows 11, .NET SDK 10.0.402, Docker Desktop 29.8.2, Microsoft Testing Platform (xunit.v3 4.0.2), Testcontainers 4.16.0 with `postgres:18.6-alpine`.

| Suite | Command | Result |
|---|---|---|
| Build, Debug and Release (warnings are errors) | `dotnet build RelayGrid.slnx -c Release` | Pass, 0 warnings |
| Unit tests | `dotnet test --project tests/UnitTests` | **96/96 pass**: URL policy (incl. decimal/hex/IPv4-mapped IP forms), blocked ranges and their boundaries, prefixed ids, event type names, cursors, endpoint domain rules |
| Integration tests (real PostgreSQL, real `bootstrap.sql`, migrations as `rg_webhooks`) | `dotnet test --project tests/IntegrationTests` | **24/24 pass**: CRUD, defaults, validation Problem Details, malformed JSON → 400, Content-Length and chunked bodies over 16 KB → 413, missing tenant → 401, cross-tenant 404 on every operation, keyset paging without gaps or duplicates, PATCH semantics, soft delete, subscription conflicts incl. 8 concurrent identical requests → exactly one, health endpoints, schema ownership, other roles denied (42501) |
| Whole solution, Release | `dotnet test --solution RelayGrid.slnx -c Release` | 120/120 pass |
| Vulnerable packages | `dotnet list RelayGrid.slnx package --vulnerable --include-transitive` | None found |
| Manual smoke on Kestrel against Compose Postgres | `dotnet run -- migrate`, then `dotnet run` + curl | Migration applied as `rg_webhooks`; ready = Healthy; create → 201; metadata IP → 400; 20 KB chunked → 413; OpenAPI lists 4 paths |

### Failures found and fixed

1. **Malformed JSON returned 500** in Development, because minimal APIs throw `BadHttpRequestException` there and the generic handler converted it. Fixed with `BadRequestExceptionHandler`, which applies in every environment.
2. **An oversized chunked body was read in full under TestServer**, because the host ignored the max-request-body-size feature. The request then failed on validation (400) instead of 413. Fixed by wrapping the body in a limiting stream, so enforcement no longer depends on the host.
3. The build failed until `global.json` opted into Microsoft Testing Platform. xunit.v3 4.x no longer supports VSTest on the .NET 10 SDK.

### Not covered

* CI on GitHub has not run yet (no remote).
* Tests ran on Windows only. Linux is expected via CI.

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
