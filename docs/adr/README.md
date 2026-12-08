# Architecture decision records

Each significant, hard-to-reverse decision has one record. A decision is never edited away: a new record supersedes it, and the old one's status line says so.

| ADR | Decision | Status |
|---|---|---|
| [ADR-0001](ADR-0001-dotnet-10-lts.md) | .NET 10 (LTS) for all backend services | Accepted |
| [ADR-0002](ADR-0002-deployable-boundaries.md) | Four backend deployables; Policy and Observability as modules | Accepted |
| [ADR-0003](ADR-0003-schema-per-service.md) | One PostgreSQL server, one schema and one role per service | Accepted |
| [ADR-0004](ADR-0004-postgres-job-store.md) | PostgreSQL is the system of record for jobs; RabbitMQ carries integration events | Accepted |
| [ADR-0005](ADR-0005-outbox-inbox-at-least-once.md) | Transactional outbox, idempotent inbox, at-least-once delivery | Accepted |
| [ADR-0006](ADR-0006-standard-webhooks-signing.md) | Sign outbound webhooks with Standard Webhooks | Accepted |
| [ADR-0007](ADR-0007-redis-token-bucket.md) | Per-tenant token-bucket rate limiting in Redis at the Gateway | Accepted |
| [ADR-0008](ADR-0008-api-key-format-and-hashing.md) | API key format `rg_<prefix>_<secret>`, SHA-256 hashed at rest | Accepted |
| [ADR-0009](ADR-0009-public-demo-sandbox-tenants.md) | Ephemeral sandbox tenants limited to Simulator destinations | Accepted |
| [ADR-0010](ADR-0010-opentelemetry-observability.md) | OpenTelemetry everywhere; `grafana/otel-lgtm` locally | Accepted |
