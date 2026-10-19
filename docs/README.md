# RelayGrid Documentation

Start with [SESSION_HANDOFF.md](SESSION_HANDOFF.md) if you are continuing development (human or AI agent).

## Map

| Audience | Document | Purpose |
|---|---|---|
| Everyone | [PRODUCT_OVERVIEW.md](PRODUCT_OVERVIEW.md) | What RelayGrid is, in plain language |
| Everyone | [GLOSSARY.md](GLOSSARY.md) | Terms explained simply |
| Everyone | [ROADMAP.md](ROADMAP.md) | Milestones and deferred scope |
| Engineers | [ARCHITECTURE.md](ARCHITECTURE.md) | Components, boundaries, lifecycle, failure handling |
| Engineers | [SERVICE_CATALOG.md](SERVICE_CATALOG.md) | Per-service responsibilities, APIs, data, config |
| Engineers | [DATA_MODEL.md](DATA_MODEL.md) | Planned schemas and tables |
| Engineers | [SECURITY.md](SECURITY.md) | Threats and controls |
| Engineers | [TESTING_STRATEGY.md](TESTING_STRATEGY.md) | Test layers, tools, commands |
| Engineers | [REQUIREMENTS.md](REQUIREMENTS.md) | Functional and non-functional requirements |
| Operators | [DEPLOYMENT_AND_COSTS.md](DEPLOYMENT_AND_COSTS.md) | Hosting options, free-tier limits, teardown |
| Decisions | [DECISIONS.md](DECISIONS.md), [adr/](adr/) | Why things are the way they are; open questions |
| Design | [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md), [assets/brand/](assets/brand/) | Chosen direction "Switchboard" (provisional): tokens, type, components, logo |
| Design | [design/design-directions.html](design/design-directions.html) | Original three proposals (open in a browser) |
| Operators | [DEPLOYMENT.md](DEPLOYMENT.md), [TROUBLESHOOTING.md](TROUBLESHOOTING.md) | Local setup (verified), known problems and fixes |
| Tracking | [TEST_RESULTS.md](TEST_RESULTS.md) | Actual test runs |
| Tracking | [IMPLEMENTATION_STATUS.md](IMPLEMENTATION_STATUS.md), [TASK_BOARD.md](TASK_BOARD.md), [CHANGELOG.md](CHANGELOG.md), [SESSION_HANDOFF.md](SESSION_HANDOFF.md) | Truthful current state |

Documents still to be created when their content exists: `USER_GUIDE.md` (M6), `API_CONTRACTS.md` (M1, generated from OpenAPI + message schemas), `SYSTEM_DIAGRAMS.md` (M4, from the real implementation), `PERFORMANCE_RESULTS.md` (first k6 run). [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md) exists.

## Planned repository layout

Directories are created when their first real content arrives. Empty placeholder projects are avoided on purpose.

| Path | Purpose | Created in |
|---|---|---|
| `docs/` | Documentation (this folder) | M0 ✅ |
| `.github/workflows` | CI (build, test, vulnerable-package check) | M1 ✅ written, not yet run on GitHub |
| `src/Gateway/RelayGrid.Gateway` | Public edge: YARP routing, auth, rate limits; hosts Policy module | M2 |
| `src/Services/PolicyService/RelayGrid.Policy` | Policy module library (API keys, tenant policies, audit) | M2 |
| `src/Services/WebhookService/RelayGrid.WebhookService` | HookRelay API + outbox relay + result consumer | M1 ✅ (endpoints, subscriptions) |
| `src/Services/JobProcessingService/RelayGrid.JobProcessingService` | TaskForge worker host | M1 |
| `src/Services/FailureSimulator/RelayGrid.FailureSimulator` | APIForge controlled receiver | M1 |
| `src/Hosts/RelayGrid.AllInOne` | Consolidated host (only if hosting Option B is chosen) | M7 |
| `src/BuildingBlocks/*` | Contracts, Messaging, Observability, Security libraries | When a second service needs them (M1+) |
| `src/Web` | React + TypeScript dashboard and landing page | M5 |
| `tests/UnitTests`, `tests/IntegrationTests`, `tests/ContractTests`, `tests/SecurityTests`, `tests/EndToEndTests`, `tests/PerformanceTests` | Test projects by type | M1–M7 |
| `infrastructure/compose` | Docker Compose files and profiles | M0 |
| `infrastructure/docker` | Dockerfiles | M1 |
| `infrastructure/monitoring` | Grafana dashboards, collector config | M4 |
| `infrastructure/cloud` | Provider-specific deployment config | M7 |
| `scripts/` | Setup, database bootstrap, demo seeding | M0+ |
| `.github/workflows` | CI/CD | M0 |

Each service is a single project with internal folders (`Domain/`, `Application/`, `Infrastructure/`, `Api/`) rather than four projects per service, which keeps the solution small while keeping layers visible.
