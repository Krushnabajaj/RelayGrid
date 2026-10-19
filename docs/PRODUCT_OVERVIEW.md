# RelayGrid Product Overview

> **Status:** product definition only. No features are built yet (2026-10-19).

**RelayGrid helps developers deliver, test and observe API integrations reliably, even when downstream services fail.**

## The problem

Most software today tells other software when something happens: "an invoice was paid", "a parcel shipped". These notifications are called **webhooks**. Sending one looks easy (it is a single HTTP request), but in practice:

* the receiving server is down, slow, or returns an error;
* the same notification arrives twice, and the receiver charges a customer twice;
* a background worker crashes halfway through and nobody notices the notification was never sent;
* one noisy customer floods the system and slows everyone else down;
* when something does go wrong, nobody can tell which step failed or why.

Teams usually rebuild retry logic, queues, signatures and dashboards from scratch, and they find the gaps during an incident.

## What RelayGrid does

| Capability | Plain-language description |
|---|---|
| **Reliable delivery** (HookRelay) | You send RelayGrid an event once. It stores it safely, delivers it to every subscribed endpoint, retries failures sensibly, and keeps a full history. Events that can't be delivered are set aside so you can resend them later. |
| **Background processing** (TaskForge) | Deliveries run as durable jobs. If a worker crashes or restarts, the job is picked up again instead of being lost. |
| **Traffic control** (Gatekeeper) | Each customer (tenant) gets API keys and fair usage limits, and can never see another tenant's data. |
| **Failure simulation** (APIForge) | A built-in test receiver can be told to fail, slow down, or recover, so you can watch retries work without setting up your own server. |
| **Observability** (TracePilot) | Every event can be followed from the moment it arrived to every delivery attempt, with timings and error details. |

## Who it is for

Backend engineers and small SaaS teams building webhook-based integrations, and platform engineers who want visibility into asynchronous delivery.

## Example workflow

1. Maya registers `https://api.example.com/hooks` and subscribes it to `invoice.paid`.
2. Her billing system sends `POST /v1/events` with an `Idempotency-Key`.
3. RelayGrid replies "accepted" within milliseconds; the event is safely stored.
4. The first delivery attempt gets `503 Service Unavailable`. RelayGrid waits a little (with randomness, so thousands of retries don't hit at once) and tries again.
5. The third attempt succeeds. The dashboard shows a timeline of all three attempts with status codes and durations, and a link to the trace.
6. Her receiver uses the `webhook-id` header to ignore any duplicate, because RelayGrid promises *at least once*, not *exactly once*.

## What RelayGrid does not do

* It does not guarantee exactly-once delivery or delivery order.
* It is not a general-purpose message broker, API gateway product or HTTP proxy.
* It does not transform payloads or run customer code.
* The public demo can only deliver to the built-in simulator, never to arbitrary URLs.
* It is a portfolio project, not a commercial service with an SLA.
