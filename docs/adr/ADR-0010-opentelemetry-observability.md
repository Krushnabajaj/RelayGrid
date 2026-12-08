# ADR-0010: OpenTelemetry everywhere; `grafana/otel-lgtm` locally

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Failures must be traceable from the original API request to every delivery attempt, across HTTP, the outbox, RabbitMQ and delayed retries. Telemetry must be real, never invented.

## Options considered
1. Vendor SDKs (Application Insights, Datadog): lock-in, usually not free.
2. **OpenTelemetry SDK and OTLP**, with a local all-in-one stack and any OTLP-compatible hosted backend.
3. Logs only: cannot show cross-service latency or causal chains.

Local stack candidates: `grafana/otel-lgtm` (Grafana, Tempo, Loki, Prometheus and a collector in one container) versus the standalone .NET Aspire dashboard (lighter, but not the same tooling as a hosted Grafana).

## Decision
OpenTelemetry with OTLP. Locally, `grafana/otel-lgtm` runs under the Compose profile `observability` (opt-in because of its memory use). Services export only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so pointing them at a hosted backend is a configuration change. Dashboards are stored as JSON in `infrastructure/monitoring/` so they are reproducible.

## Consequences
* Trace context is stored with outbox rows and jobs ([ADR-0005](ADR-0005-outbox-inbox-at-least-once.md)), and retries use span links.
* Metric cardinality stays low: no tenant id or delivery id as a metric label (those go on traces and logs).
* The dashboard's Observability page uses RelayGrid's own records and links to traces, so it works even when the telemetry backend is unavailable.

## Verification
`DeliveryPipelineTests.One_event_is_one_trace_from_the_api_call_through_the_broker_to_the_delivery_attempt` captures spans in process and asserts that the API request, the publish, the consume, the delivery attempt and the result consumption share one trace id. Manually, one `POST /v1/events` appears in Tempo as a single trace across all four services.
