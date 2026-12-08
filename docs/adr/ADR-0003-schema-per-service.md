# ADR-0003: One PostgreSQL server, one schema and one role per service

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Microservices should own their data, but a database server per service is expensive and unnecessary at this scale, on small hosting plans and on a laptop alike.

## Options considered
1. Database server per service: strongest isolation; four times the operational cost.
2. Shared schema, shared tables: cheapest; invites cross-service joins that silently couple services.
3. **Shared server, a schema per service, and a login role per service with privileges only on its own schema.**

## Decision
Option 3. Schemas `policy`, `webhooks`, `jobs` and `simulator`. Each service has its own EF Core DbContext, a migrations history table inside its schema, and a connection string using its own role.

## Rationale
PostgreSQL enforces ownership: `rg_jobs` cannot `SELECT` from `webhooks.deliveries`. Moving a schema to its own server later is a dump and restore plus a connection-string change.

## Consequences
* No cross-schema joins or foreign keys. Data needed across services travels by API or message.
* A shared server is a shared failure domain and a shared resource limit (connections, CPU); see [KNOWN_LIMITATIONS.md](../KNOWN_LIMITATIONS.md). Each service bounds its connection pool (30 by default) so one service cannot exhaust the server.
* A bootstrap script creates the roles and grants; each service applies its migrations with `-- migrate` as its own role.

## Verification
`SchemaOwnershipTests` checks that migrations create tables only in the service's schema, owned by its role, and that every other role is refused with `permission denied`. `scripts/database/verify-isolation.sh` checks the same rules against the local Compose database (28 checks).
