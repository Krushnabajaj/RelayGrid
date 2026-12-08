# ADR-0010: OpenTelemetry everywhere; `grafana/otel-lgtm` locally, Grafana Cloud Free for the demo

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Failures must be traceable from the original API request to every delivery attempt, across HTTP, the outbox, RabbitMQ and delayed retries. Telemetry must be real, never invented.

## Options considered
1. Vendor SDKs (Application Insights, Datadog): lock-in, usually not free.
2. **OpenTelemetry SDK + OTLP**, with a local all-in-one stack and a hosted free tier.
3. Logs only: cannot show cross-service latency or causal chains.

Local stack candidates: `grafana/otel-lgtm` (Grafana + Tempo + Loki + Prometheus + collector, one container) vs. the .NET Aspire standalone dashboard (lighter, but not the same tooling as Grafana Cloud).

## Decision
OpenTelemetry with OTLP. Locally `grafana/otel-lgtm` under a Compose profile `observability` (opt-in because of memory use). Demo: Grafana Cloud Free (10K series, 50 GB logs, 50 GB traces, 14-day retention, no card; verified 2026-10-19). Dashboards stored as JSON in `infrastructure/monitoring/` so they are reproducible.

## Consequences
* Trace context must be stored with outbox rows and jobs (ADR-0005), and retries use span links.
* Metric cardinality must stay well under 10K series: no tenant id or delivery id as a metric label (those go on traces and logs).
* The in-app Observability page uses RelayGrid's own records and links to traces; it works even when the telemetry backend is unavailable.

## Verification
E2E test asserts that one event produces a connected trace (API span → publish → consume → attempt) by querying the local Tempo API; cardinality check in CI.
