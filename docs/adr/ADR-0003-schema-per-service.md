# ADR-0003: One PostgreSQL server, one schema and one role per service

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Microservices should own their data, but a database server per service is expensive and pointless at this scale (Neon Free gives 1 GB per project; local machines have limited RAM).

## Options considered
1. Database server per service: strongest isolation; 4× operational cost.
2. Shared schema, shared tables: cheapest; invites cross-service joins that silently couple services.
3. **Shared server, schema per service, login role per service with privileges only on its own schema.**

## Decision
Option 3. Schemas `policy`, `webhooks`, `jobs`, `simulator`. Each service has its own EF Core DbContext, migrations history table inside its schema, and connection string using its own role.

## Rationale
PostgreSQL enforces ownership: `rg_jobs` physically cannot `SELECT` from `webhooks.deliveries`. Moving a schema to its own server later is a dump/restore plus a connection-string change.

## Consequences
* No cross-schema joins or foreign keys. Data needed across services travels by API or message.
* A shared server is a shared failure domain and a shared resource limit (connections, CPU). Documented in KNOWN_LIMITATIONS.
* Bootstrap script must create roles and grants; migrations run per service as that service's role (or an owner role in CI).

## Verification
Integration test: connecting as `rg_jobs` and querying `webhooks.events` fails with `permission denied`.
