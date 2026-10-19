# Deployment and Costs

> **Status: PROPOSED. Nothing is deployed, no cloud account has been created, and no paid resource exists.**
> Free-tier facts below were checked against the providers' official pages on **2026-10-19**. Free tiers change; re-check before creating anything. Items marked *unverified* could not be confirmed from an official source on that date.

## 1. The constraint that drives everything

RelayGrid needs one process that runs **continuously** (the Job Service worker: it schedules retries and recovers leases). Every other component is request-driven or a managed data service.

Finding (2026-10-19): **no verified provider offers an always-on container at $0 without a payment card.**

* Google Cloud Run requires a billing account (card) even for the free tier. An always-on worker (worker pool or min-instances) costs roughly $25/month at 1 vCPU, which is our estimate from the published free allowance, not a quote.
* Render, Koyeb free instances: web services only, no background workers; they spin down when idle.
* Fly.io: no free tier for new organisations.
* Azure Container Apps: card required; scale-to-zero only.
* Oracle Cloud Always Free (Ampere A1) and GCP e2-micro: genuinely always-on at $0, but **both require a card for identity verification** (not charged unless you upgrade).

Because the job store is durable (jobs live in PostgreSQL with leases, ADR-0004), a worker that *sleeps* is safe: retries due during sleep simply run late when it wakes. That makes a no-card option possible, at the cost of slower retries in the demo.

## 2. Hosting options (decision required: open question Q2)

| | Option A: Oracle Always Free VM | Option B: no card, sleeping host | Option C: local-only showcase |
|---|---|---|---|
| Frontend | Cloudflare Pages | Cloudflare Pages | none (screenshots/video in README) |
| Backend | 1 Ampere A1 VM (2 OCPU / 12 GB of the free allowance) running the **distributed** topology with Docker Compose | Render Free web service running the **consolidated** `AllInOne` host | Docker Compose on your machine |
| PostgreSQL | On the VM *or* Neon Free | Neon Free (Singapore) | Container |
| RabbitMQ | On the VM *or* CloudAMQP Little Lemur | CloudAMQP Little Lemur (Mumbai) | Container |
| Redis | On the VM *or* Upstash Free | Upstash Free | Container |
| Telemetry | Grafana Cloud Free | Grafana Cloud Free | Local `grafana/otel-lgtm` |
| Card needed | **Yes** (Oracle verification) | No for Pages/Neon/CloudAMQP/Upstash/Grafana; Render *may* ask for card verification (forum report) | No |
| Demo behaviour | Always on; retries on time | First visit after 15 idle minutes waits about 1 min for a cold start; retries during sleep run late | Only when you run it |
| Main risk | Oracle reclaims Always Free VMs idle for 7 days (CPU, network and memory 95th percentile all < 20%); A1 capacity in your home region *unverified* | Cold starts; Neon/Upstash quotas; worker shares one process with the API | No public link |

**Recommendation:** develop locally (Option C) through milestone M6, then deploy **Option A** if you are willing to add a card for Oracle's verification, otherwise **Option B**. The architecture supports both without code changes (ARCHITECTURE.md §14). No account will be created until you choose.

## 3. Provider facts (checked 2026-10-19)

| Provider / plan | Relevant free limits | Card | Sleep / suspend | Over-quota behaviour | Region near India | Source |
|---|---|---|---|---|---|---|
| **Neon** Free | 100 CU-hours/project/month, autoscale ≤ 2 CU, 1 GB storage/project, 5 GB egress; PgBouncer pooler (transaction mode) | No | Compute suspends after 5 min idle (not configurable on Free) | Compute suspended until next month (CU-hours/egress); writes blocked (storage); data kept | Singapore (`aws-ap-southeast-1`); no Mumbai | neon.com/pricing, neon.com/docs/connect/connection-pooling |
| **CloudAMQP** Little Lemur | 1M messages/month, 20 connections, 100 queues, 10,000 queued messages, 28-day idle queue TTL | No | Instance deleted after 2 months with no publish/consume (warning email first) | Warning emails at 70%/100%; blocking mechanism *unverified* | Mumbai (`ap-south-1`), Singapore | cloudamqp.com/plans.html, /docs/faq.html |
| **Upstash Redis** Free | 500K commands/month, 250 MB, 10 GB bandwidth; TLS mandatory | No | None stated | `ERR max requests limit exceeded`; no billing without a payment method | Mumbai listed; free-plan availability *unverified* | upstash.com/pricing/redis |
| **Cloudflare Pages** Free | Static requests unlimited; 500 builds/month; 20,000 files; Pages Functions share Workers Free 100K requests/day | *unverified* | n/a | Functions → 429; static assets keep serving | Global CDN | developers.cloudflare.com/pages/platform/limits |
| **Grafana Cloud** Free | 10K active metric series, 50 GB logs, 50 GB traces, 14-day retention, 3 users; OTLP over HTTP | No | n/a | Data over limit dropped, not billed (forum + usage-limits doc) | *unverified* | grafana.com/pricing |
| **Oracle Cloud** Always Free | Ampere A1: 1,500 OCPU-hours + 9,000 GB-hours/month (≈ 2 OCPU / 12 GB continuous); 200 GB block storage; 10 TB egress | **Yes** (verification) | Reclaimed if idle 7 days (all < 20%) | Always Free resources are not billed unless account upgraded | Home region only; India region A1 capacity *unverified* | docs.oracle.com … freetier |
| **Render** Free web service | 750 instance-hours/month; no background workers on Free | Sometimes (forum report) | Spins down after 15 min idle; ~1 min cold start | Suspends if no card | Singapore | render.com/docs/free |
| **Google Cloud Run** | Request-based: 2M requests, 180K vCPU-s, 360K GiB-s per month | **Yes** (billing account) | Scale to zero | Billed overage; budget spend caps GA 2026-10-12 | Mumbai, Singapore | docs.cloud.google.com/free |

Implications already reflected in the design:

* **Neon pooler limits:** no session-level `SET`, no `LISTEN/NOTIFY`, no session advisory locks through the pooler. We do not rely on any of them (dispatcher wake-ups come from RabbitMQ and in-process signals; future RLS would use `SET LOCAL` inside transactions). Migrations use the direct, non-pooled host.
* **Neon compute hours:** the worker uses event-driven scheduling with long idle sweeps (ARCHITECTURE.md §9.3a) so the database can suspend.
* **Upstash commands:** StackExchange.Redis background traffic (keep-alives, config checks) probably counts towards the quota. That is our inference, not verified. We will raise the keep-alive interval and measure actual usage in the console before relying on it.

## 4. Estimated demo usage (to be replaced with measurements)

Assumption: up to 50 demo events/day, average 3 attempts each.

| Resource | Estimate/month | Free limit | Headroom |
|---|---|---|---|
| RabbitMQ messages (requested + attempt-completed) | ≈ 50 × 30 × (1 + 3) = 6,000 | 1,000,000 | large |
| Redis commands (rate limit + cache, plus unknown client background traffic) | ≈ 20,000–100,000 (*to be measured*) | 500,000 | probably fine; measure |
| Neon CU-hours (0.25 CU, awake ≈ 4 h/day) | ≈ 30 | 100 | moderate; depends on idle behaviour |
| Neon storage | < 100 MB with 7-day sandbox retention | 1 GB | large |
| Grafana traces/logs | < 1 GB | 50 GB each | large |

## 5. If we exceed the free tier

We will not upgrade any plan without your explicit approval. Default behaviour is a hard stop (Neon suspends, Upstash errors, Grafana drops data). Paid prices were **not verified** on 2026-10-19 except: Fly.io's smallest machine is about $2.19/month, and an always-on 1 vCPU Cloud Run worker is roughly $25/month (our estimate). Before any upgrade we will re-check the official pricing page and record the figure here.

## 6. Teardown (to be completed per provider when resources exist)

| Provider | How to delete | Notes |
|---|---|---|
| Cloudflare Pages | Dashboard → Workers & Pages → project → Settings → Delete | |
| Neon | Console → Project settings → Delete project | Deletes all branches and data |
| CloudAMQP | Console → instance → Delete | |
| Upstash | Console → database → Settings → Delete | |
| Grafana Cloud | Portal → stack → Delete | |
| Oracle Cloud | Terminate the instance *and* its boot volume | Also check for reserved public IPs |
| Render | Service → Settings → Delete service | |

## 7. Change log for this document

| Date | Change |
|---|---|
| 2026-10-19 | Initial research and options; no resources created. |
