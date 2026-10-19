# RelayGrid Data Model

> **Status: PROPOSED (2026-10-19).** No tables exist yet. Column lists are the planned shape for the first migrations and will be revised as tests are written. Types are PostgreSQL.

Conventions:

* Primary keys are `uuid` **version 7** (time-ordered, generated in .NET with `Guid.CreateVersion7()`), which keeps B-tree inserts mostly sequential. APIs show them with a type prefix (`evt_…`, `ep_…`, `dlv_…`, `att_…`, `job_…`, `key_…`) so ids are self-describing in logs and support tickets.
* Every tenant-owned table has `tenant_id uuid not null`, and every tenant-scoped index starts with `tenant_id`.
* Timestamps are `timestamptz`, stored in UTC.
* Optimistic concurrency uses PostgreSQL's `xmin` system column through EF Core where rows are updated by more than one code path.
* `is_sample boolean` marks seeded demonstration rows so the UI can label them.

## Schema `policy` (owner: Gateway / Policy module)

| Table | Key columns | Notes |
|---|---|---|
| `tenants` | `id`, `name`, `kind` (`standard` \| `sandbox`), `created_at`, `expires_at` (sandbox only), `disabled_at` | Sandbox tenants expire (planned 24 h) and are purged by a cleanup job. |
| `api_keys` | `id`, `tenant_id`, `prefix` (unique, public part), `secret_hash` (bytea, SHA-256), `scopes` (text[]), `created_at`, `expires_at`, `revoked_at`, `last_used_at` | Plaintext secret is shown once at creation and never stored. |
| `tenant_policies` | `tenant_id` (PK), `rate_limit_per_sec`, `burst`, `daily_event_quota`, `max_payload_bytes`, `allowed_destinations` (`any_public` \| `simulator_only`), `updated_at` | Defaults per tenant kind. |
| `audit_log` | `id`, `tenant_id`, `actor` (key id / session id), `action`, `target_type`, `target_id`, `occurred_at`, `ip_hash`, `details` (jsonb, no secrets) | Append-only. Written for key create/rotate/revoke, policy change, endpoint secret rotation, replay, cancel. |
| `sandbox_sessions` | `id`, `tenant_id`, `token_hash`, `created_at`, `expires_at` | Only if the sandbox-session approach in ADR-0009 is approved. |

## Schema `webhooks` (owner: Webhook Service)

| Table | Key columns | Notes |
|---|---|---|
| `endpoints` | `id`, `tenant_id`, `url`, `description`, `enabled`, `signing_secret_enc` (bytea, encrypted), `previous_secret_enc`, `previous_secret_expires_at`, `timeout_ms`, `retry_policy` (`standard` \| `demo-fast` \| jsonb override), `created_at`, `disabled_reason` | Signing secrets must be *readable* to sign, so they are encrypted (AES-GCM, key from configuration), not hashed. |
| `event_types` | `tenant_id`, `name` (e.g. `invoice.paid`), `description`, `archived_at` | Unique `(tenant_id, name)`. |
| `subscriptions` | `id`, `tenant_id`, `endpoint_id`, `event_type` (or `*`), `created_at` | Unique `(endpoint_id, event_type)`. |
| `events` | `id`, `tenant_id`, `event_type`, `payload` (**json**), `payload_bytes`, `payload_sha256`, `idempotency_key`, `request_hash`, `occurred_at`, `accepted_at`, `is_sample` (correlation/trace columns arrive with M4) | **Implemented 2026-10-20.** Immutable after insert. Unique `(tenant_id, idempotency_key)` where not null. `json`, not `jsonb`, so the payload is delivered byte-for-byte as received. Idempotency records live on the event itself (no separate table). |
| `deliveries` | `id`, `tenant_id`, `event_id`, `endpoint_id`, `state`, `attempt_count`, `last_applied_attempt`, `replay_generation`, `next_attempt_at`, `last_status_code`, `last_error`, `created_at`, `completed_at` | Index `(tenant_id, state, created_at desc)` for the deliveries list; `(tenant_id, endpoint_id, created_at desc)`. |
| `delivery_attempts` | `id`, `tenant_id`, `delivery_id`, `attempt_number`, `replay_generation`, `outcome` (`success` \| `retryable` \| `non_retryable` \| `unknown` \| `blocked`), `status_code`, `duration_ms`, `error_kind`, `error_message` (truncated), `response_snippet` (≤ 2 KB, optional), `trace_id`, `started_at`, `finished_at`, `superseded` | Unique `(delivery_id, replay_generation, attempt_number, superseded)`. |
| `idempotency_records` | `tenant_id`, `key`, `request_hash`, `response_status`, `response_body`, `created_at` | 24 h retention. May be merged with `events` if the only idempotent endpoint stays `POST /v1/events`. |
| `outbox` | `id`, `message_type`, `payload` (jsonb), `traceparent`, `created_at`, `published_at`, `publish_attempts` | Partial index on `created_at` where `published_at is null`. |
| `inbox` | `consumer`, `message_id`, `processed_at` | PK `(consumer, message_id)`. |

## Schema `jobs` (owner: Job Service)

| Table | Key columns | Notes |
|---|---|---|
| `jobs` | `id`, `tenant_id`, `job_type` (`webhook.deliver`), `dedup_key` (unique), `payload` (jsonb: delivery id, generation, attempt policy snapshot), `state`, `attempt_count`, `max_attempts`, `run_at`, `lease_owner`, `lease_expires_at`, `lease_token` (bigint), `cancel_requested_at`, `traceparent`, `created_at`, `completed_at` | Partial index `(run_at) where state = 'Queued'` drives claiming; `(lease_expires_at) where state = 'Running'` drives recovery. |
| `job_executions` | `id`, `job_id`, `attempt_number`, `worker_id`, `lease_token`, `started_at`, `finished_at`, `outcome`, `error_kind`, `superseded` | Append-only execution history. |
| `workers` | `id`, `host`, `version`, `started_at`, `last_heartbeat_at`, `active_jobs`, `state` (`running` \| `draining` \| `stopped`) | Heartbeat every 10 s; "unhealthy" if older than 30 s. |
| `outbox`, `inbox` | as above | |

## Schema `simulator` (owner: Simulator)

| Table | Key columns | Notes |
|---|---|---|
| `scenarios` | `id`, `tenant_id`, `name`, `mode` (`always_ok` \| `always_fail` \| `fail_first_n` \| `flaky_percent` \| `slow` \| `timeout` \| `status_sequence`), `params` (jsonb), `verify_signature`, `created_at`, `expires_at` | Bounded parameters (delay ≤ 30 s, n ≤ 20). |
| `received_requests` | `id`, `scenario_id`, `tenant_id`, `webhook_id`, `received_at`, `signature_valid`, `responded_status`, `responded_after_ms`, `body_bytes` | Bodies are not stored, only sizes and verification results. Retained 24 h. |

## Retention (planned defaults)

| Data | Retention | Mechanism |
|---|---|---|
| Events, deliveries, attempts | 30 days (7 days for sandbox tenants) | Daily cleanup job, batch deletes |
| Outbox / inbox | 7 days after publish/process | Cleanup job |
| Job executions | 30 days | Cleanup job |
| Simulator received requests | 24 hours | Cleanup job |
| Audit log | 1 year (no sandbox) | Cleanup job |
