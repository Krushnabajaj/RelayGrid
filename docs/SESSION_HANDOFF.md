# Session Handoff

> Read this first. Then verify it against the repository: `git log`, `git status`, and the files themselves. If they disagree, the repository wins, and you should fix this document.

**Last updated:** 2026-10-19 (end of session 1)

## 1. Project summary
RelayGrid is a portfolio-grade webhook delivery, job processing and observability platform in .NET 10 + React. See [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) and [ARCHITECTURE.md](ARCHITECTURE.md).

## 2. Current phase
**M0 Foundations: planning complete, waiting on owner decisions.**

## 3. Current milestone
M0. Blocked on RG-003 (owner answers Q1–Q5 in [DECISIONS.md](DECISIONS.md)).

## 4. Completed (verified)
* Repository inspected: it was an empty folder, not a git repository.
* Planning documents written (all marked *Proposed*).
* Ten ADRs drafted, all in *Proposed* status.
* Free-tier research with sources, checked 2026-10-19.
* Three visual directions built as a standalone HTML preview at `docs/design/design-directions.html`, also published as a private artifact for the owner: https://claude.ai/artifact/AgRkGsJgfGY1dFk4ooUTWm
* Git initialised; initial commit contains documentation only.

## 5. Partially implemented
Nothing. There is no code.

## 6. Remaining
Everything in [TASK_BOARD.md](TASK_BOARD.md), from RG-004 onward.

## 7. Repository structure (actual)
```
README.md  .gitignore  .editorconfig
docs/      (all planning docs, adr/, design/design-directions.html)
```
The planned layout is in [docs/README.md](README.md#planned-repository-layout). Directories are created only when real content arrives.

## 8. Decisions made
All *Proposed*, none Accepted yet: ADR-0001 to ADR-0010. The most consequential:
* 4 backend deployables; Policy is a module inside the Gateway (ADR-0002).
* Schema and role per service on one PostgreSQL server (ADR-0003).
* PostgreSQL is the job system of record; RabbitMQ carries integration events and wake-ups (ADR-0004).
* Outbox and inbox, at-least-once delivery (ADR-0005).
* Event-driven dispatcher with adaptive timer, because Neon Free cannot afford constant polling (ARCHITECTURE §9.3a).

## 9. Technologies and versions (verified 2026-10-19; nothing installed into the project yet)
.NET SDK 10.0.402 / runtime 10.0.13 (installed locally) · Npgsql EF Core 10.0.3 · OpenTelemetry .NET 1.20.0 · RabbitMQ.Client 7.2.2 · Testcontainers 4.16.0 · PostgreSQL 18 · RabbitMQ 4.3 · Redis 8.x (AGPLv3 option) or Valkey 9.1 · React 19.3 · Vite 8.3 · TypeScript 7.0.
Re-check before pinning.

## 10. Run commands
None yet.

## 11. Test commands
None yet.

## 12. Test results / known failures
No tests exist.

## 13. Database migrations
None.

## 14. Environment requirements (owner's machine, observed 2026-10-19)
* Windows 11, Git Bash and PowerShell 5.1.
* .NET SDK 9.0.319 and 10.0.402 installed.
* **Node.js 20.16.0 is installed. It is end-of-life (2026-04-30) and below Vite 8's minimum (20.19). Upgrade to Node 24 LTS.**
* **Docker 29.8 is installed but the engine was not running.** Start Docker Desktop before M0 work.
* k6 and GitHub CLI (`gh`) are not installed.
* **The project lives under OneDrive.** Sync can corrupt `.git`, slow `node_modules` and break Docker bind mounts. Moving the project out of OneDrive is recommended (Q5).

## 15. Deployment status
Not deployed. No cloud accounts were created by the agent.

## 16. Known bugs / blockers
* RG-003: owner decisions Q1–Q5.
* RG-004: Node.js upgrade and Docker engine startup on the owner's machine.

## 17. Relevant files
| File | Responsibility |
|---|---|
| docs/ARCHITECTURE.md | Source of truth for the design |
| docs/DATA_MODEL.md | Planned tables per schema |
| docs/SECURITY.md | Controls and their required tests |
| docs/DECISIONS.md | ADR index and open questions |
| docs/TASK_BOARD.md | Prioritised tasks RG-001 onwards |
| docs/design/design-directions.html | Visual proposals A, B and C |

## 18. Next recommended task
Once Q1–Q3 are answered: **RG-005 and RG-006**. Create the solution skeleton (`global.json` pinned to 10.0.4xx, `Directory.Build.props` with nullable enabled and warnings as errors, `Directory.Packages.props`), plus `infrastructure/compose/docker-compose.yml` with PostgreSQL 18, RabbitMQ 4.x (management) and Redis, with health checks and a bootstrap SQL script that creates the four schemas and roles.

## 19. Acceptance criteria for that task
* `dotnet build` succeeds on a clean checkout.
* `docker compose up -d` brings all three dependencies to `healthy`.
* Connecting as `rg_jobs` and selecting from `webhooks.<any table>` fails with permission denied, shown by a script or a test.
* `.env.example` contains placeholders only; `.env` is git-ignored.
* CHANGELOG, IMPLEMENTATION_STATUS, TASK_BOARD and this file are updated with real command output.

## 20. Warnings for the next agent
* Do **not** treat any *Proposed* ADR or design direction as approved. Check DECISIONS.md for owner answers.
* Do not create cloud accounts, paid resources or domains. Ask first.
* Do not create empty projects or placeholder directories.
* Never mark a feature tested without naming the passing test.
* The worker must not poll the database constantly (Neon cost constraint, ARCHITECTURE §9.3a).

## 21. Links
[ARCHITECTURE](ARCHITECTURE.md) · [DECISIONS](DECISIONS.md) · [ADRs](adr/) · [SERVICE_CATALOG](SERVICE_CATALOG.md) · [TESTING_STRATEGY](TESTING_STRATEGY.md) · [DEPLOYMENT_AND_COSTS](DEPLOYMENT_AND_COSTS.md) · [ROADMAP](ROADMAP.md)
