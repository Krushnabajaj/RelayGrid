# Decision Log

Index of architecture and product decisions. Full reasoning lives in [adr/](adr/). Statuses: **Proposed** (drafted, awaiting owner review), **Accepted**, **Superseded**, **Open** (needs owner input before drafting).

| ID | Decision | Status | Date |
|---|---|---|---|
| [ADR-0001](adr/ADR-0001-dotnet-10-lts.md) | .NET 10 LTS for all backend services | Proposed | 2026-10-19 |
| [ADR-0002](adr/ADR-0002-deployable-boundaries.md) | 4 backend deployables (gateway+policy module, webhook, job, simulator); optional consolidated host | Proposed | 2026-10-19 |
| [ADR-0003](adr/ADR-0003-schema-per-service.md) | One PostgreSQL server, schema + role per service | Proposed | 2026-10-19 |
| [ADR-0004](adr/ADR-0004-postgres-job-store.md) | PostgreSQL is the job system of record; RabbitMQ for integration events and wake-ups | Proposed | 2026-10-19 |
| [ADR-0005](adr/ADR-0005-outbox-inbox-at-least-once.md) | Transactional outbox + inbox; at-least-once semantics | Proposed | 2026-10-19 |
| [ADR-0006](adr/ADR-0006-standard-webhooks-signing.md) | Standard Webhooks signing (HMAC-SHA256 `v1`) | Proposed | 2026-10-19 |
| [ADR-0007](adr/ADR-0007-redis-token-bucket.md) | Redis token bucket at the Gateway, local fallback | Proposed | 2026-10-19 |
| [ADR-0008](adr/ADR-0008-api-key-format-and-hashing.md) | API keys `rg_<prefix>_<secret>`, SHA-256 at rest | Proposed | 2026-10-19 |
| [ADR-0009](adr/ADR-0009-public-demo-sandbox-tenants.md) | Public demo via ephemeral sandbox tenants, Simulator-only destinations | Proposed, **needs approval** | 2026-10-19 |
| [ADR-0010](adr/ADR-0010-opentelemetry-observability.md) | OpenTelemetry; local `grafana/otel-lgtm`; Grafana Cloud Free | Proposed | 2026-10-19 |

## Open questions for the project owner

| # | Question | Why it matters | Blocks |
|---|---|---|---|
| ~~Q1~~ | ~~Which visual direction and logo?~~ **Answered 2026-10-19: A, Switchboard (with its Relay Path logo), provisional.** Default theme assumed dark-first with a full light theme; owner may revise. | Branding is the owner's decision | Unblocked |
| Q2 | Cloud hosting: Option A (Oracle Always Free, card for verification), B (no card, sleeping host) or C (local only)? | Payment-method requirement; demo behaviour | Deployment (M7) |
| Q3 | Approve ADR-0009 (sandbox tenants, no user accounts in MVP)? | Security assumption and scope | Gateway auth (M2), demo (M6) |
| Q4 | Repository licence (MIT, Apache-2.0, or none/all rights reserved)? | Public portfolio repo; hard to change after contributions | Public GitHub push |
| Q5 | Move the project out of OneDrive (e.g. `C:\dev\RelayGrid`)? | OneDrive sync conflicts with `.git`, `node_modules`, `bin/obj` and Docker bind mounts | Comfortable development from M1 |

## Product decisions (non-ADR)

| Date | Decision | Status |
|---|---|---|
| 2026-10-20 | **Logo: the owner's "Layered Processing Chip" artwork, final.** It is used everywhere (favicon, navbar, hero, README, social preview) as the same image, only resized; no redrawn variants. Supersedes the Relay Path logo. Known trade-off accepted: low legibility at 16 px. Assets and usage are in [DESIGN_SYSTEM.md §9](DESIGN_SYSTEM.md#9-logo-layered-processing-chip) | **Accepted (final)** |
| 2026-10-19 | Visual direction A "Switchboard", recorded in [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md). Owner said "for now, will change later", so all UI styling must go through a single token file, keeping a later change of direction cheap. (Its "Relay Path" logo was superseded on 2026-10-20.) | **Accepted (provisional)** |
| 2026-10-19 | "RelayGrid" remains a working name; no domain purchase | Accepted (from brief) |
| 2026-10-19 | No pricing page, testimonials, customer logos or usage claims on the landing page | Accepted (from brief) |
| 2026-10-19 | Ordered delivery, per-endpoint circuit breaker, RLS, owner accounts, payload transformations: deferred beyond MVP | Proposed |
