# Performance results

Measured on **2026-10-20** with k6 against the local stack. Every number below comes from a k6 summary or from SQL over timestamps RelayGrid stores. Nothing is estimated. These are laptop numbers for finding bottlenecks, not capacity promises.

**Summary:** the runs found four bottlenecks that functional tests could not. Fixing them, and raising the per-endpoint concurrency limit for the test, cut the time to deliver 6,000 events (100 events/s for 60 s, one endpoint) from **116 s to 61 s**: delivery kept pace with acceptance (runs 1 and 7 below). With the default settings the pipeline keeps pace at 50 events/s (run 8).

## Setup

| | |
|---|---|
| Machine | A laptop with an Intel Core i5-1135G7 (4 cores / 8 threads) and 16 GB RAM |
| Docker | Docker 29.8; VM with 8 CPUs, 7.6 GB. It runs PostgreSQL 18.6, RabbitMQ 4.3.6, Redis 8.2.2, Grafana LGTM 0.37.0 and k6 |
| Services | Webhook Service and Job Service on the host via `scripts/development/start-local.sh --observability`: **Debug build**, Development environment, console logging at Information, OpenTelemetry export on |
| Load | `tests/PerformanceTests/ingest.js` on `grafana/k6:1.3.0`, constant arrival rate, one tenant, **one endpoint** subscribed to every event |
| Receiver | The Job Service's own `/health/live`, which answers a POST with 200 in about 1 ms, so the numbers measure RelayGrid rather than a network |

Everything shares one laptop: load generator, services, broker, database and telemetry backend. That inflates latency compared with separate machines.

```bash
bash scripts/development/start-local.sh --observability
```

```bash
docker run --rm -i -e K6_NO_USAGE_REPORT=true -e BASE=http://host.docker.internal:5101 -e RATE=100 -e DURATION=60s grafana/k6:1.3.0 run - < tests/PerformanceTests/ingest.js
```

At the end, k6 prints the tenant and how long the pipeline took to deliver everything. To see where the time went, run [stage-lag.sql](../tests/PerformanceTests/stage-lag.sql) for that tenant. Live graphs are at http://127.0.0.1:3000 (dashboard *RelayGrid delivery overview*).

## Results

"Delivered by" is when the last delivery succeeded, counted from the start of the run (1 s resolution). A value equal to the run's duration means the pipeline kept pace.

| # | Code and config | Load | Accepted (202) | Accept latency p50 / p95 / p99 | Failed requests | Delivered by | Limiting stage |
|---|---|---|---|---|---|---|---|
| 1 | Before fixes, defaults | 100/s × 60 s | 6,000 | 19.9 / 51.5 / 136 ms | 0 | **116 s** | Outbox relay: about 59 messages/s; relay lag p50 28.4 s |
| 2 | 1 + higher concurrency (32 workers, 16 per endpoint) | 100/s × 60 s | 6,001 | 24.2 / 158 / 212 ms | 0 | 122 s | Same relay limit: worker settings can't help upstream of the jobs |
| 3 | Relay publishes in batches | 100/s × 60 s | 6,001 | 30.4 / 64.8 / 105 ms | 0 | 120 s | Job Service intake: one message at a time, about 65/s; consume lag p50 24.6 s |
| 4 | 3 + concurrent `delivery.requested` consumer | 100/s × 60 s | 6,001 | 27.9 / 67.9 / 117 ms | 0 | 136 s | Dispatch (claim lag p50 52 s) and the serial result consumer in the Webhook Service (lag p50 16 s) |
| 5 | 4 + concurrent result consumer (**current defaults**) | 100/s × 60 s | 6,001 | 22.1 / 58.7 / 95.1 ms | 0 | 104 s | Per-endpoint limit of 4 concurrent attempts: about 58 deliveries/s to one endpoint |
| 6 | 5 + 32 workers, 32 per endpoint | 100/s × 60 s | 5,996 | 45.0 / 101 / 293 ms | **3 (0.05 %)** | 61 s | Kept pace, but PostgreSQL ran out of connections (`53300`) |
| 7 | 6 + bounded connection pools | 100/s × 60 s | 6,001 | 66.5 / 159 / 241 ms | 0 | **61 s** | Kept pace; acceptance slower because everything contends for one laptop |
| 8 | Current defaults | 50/s × 150 s | 7,500 | 19.2 / 53.7 / 100 ms | 0 | **150 s** | Kept pace. Stage medians: relay 42 ms, intake 0.6 ms, claim 23 ms (p95 3.8 s), attempt 11 ms |

A first run had a script bug: each k6 virtual user picked its own tenant, so events matched no subscription. It still measured acceptance alone: 100/s with p50 / p95 / p99 of 8.5 / 27.3 / 45.6 ms and no errors.

## What the runs found, and what changed

1. **The outbox relay waited for each broker confirm in turn** (runs 1–2). A persistent message on a quorum queue takes about 17 ms to confirm, which capped publishing at about 59 messages/s. A backlog was invisible to the API, but a delivery started up to 40 s after its event was accepted. **Fix:** `RabbitMqPublisher.PublishBatchAsync` sends the whole batch, then awaits all the confirms. That is RabbitMQ.Client 7's recommended pattern. A failure affects only its own message. Relay lag fell from 28 s to 63 ms (p50).
2. **Consumers handled one message at a time** (runs 3–4). RabbitMQ.Client dispatches serially by default. **Fix:** consumer concurrency is now set per consumer (`AddMessageConsumer(..., concurrency)`). It is 8 for job creation, an idempotent insert, and 8 for attempt results. The result handler now locks the delivery row (`FOR UPDATE`), so results for the same delivery take turns. The existing generation and attempt guards then decide the outcome whatever the arrival order. A new test publishes results out of order to prove it.
3. **One endpoint is limited to 4 concurrent attempts by design** (run 5). This protects receivers and keeps a slow endpoint from taking every worker. Its ceiling follows Little's law: **throughput per endpoint ≈ limit ÷ attempt time**. Against this 1 ms receiver that is about 58/s. Against a receiver that takes 200 ms it would be about 20/s. `Worker:MaxConcurrentPerEndpoint` raises it (run 7).
4. **Connection pools could exceed PostgreSQL's limit** (run 6). Npgsql's default pool is 100 per service, against the server's default `max_connections` of 100. **Fix:** each service's pool defaults to 30 unless the connection string sets one, so a burst waits briefly instead of failing.
5. **Latency histograms used OpenTelemetry's default buckets** (0, 5, 10, 25 …). Every sub-5 value fell into the first bucket, so the dashboard showed a 30 ms claim lag as 4.75 s and a 1 ms delivery as 2.5 ms. **Fix:** bucket boundaries suited to each unit (`InstrumentAdvice`). Metrics now export every 10 s when observability is on; the SDK default is 60 s, too coarse for per-minute rates.

Two regression tests guard the changes: `RabbitMqPublisherTests` (order preserved, one unroutable message fails alone) and `A_burst_of_events_is_delivered_exactly_once_each`.

## Not measured yet

* Many endpoints, slow or failing receivers (retries, backoff), and more than one Job Service instance.
* Release builds, or the services running as containers (`infrastructure/compose/app.yml`).
* The Gateway path (API keys, Redis rate limits). These runs sent events straight to the Webhook Service.
* Long runs (memory, connection churn) and recovery from a broker or database restart under load.
