# RelayGrid data model

The tables below match the EF Core migrations in each service's `Infrastructure/Migrations` folder. Types are PostgreSQL.

Conventions:

* Primary keys are `uuid` **version 7** (time-ordered, generated in .NET with `Guid.CreateVersion7()`), which keeps B-tree inserts mostly sequential. APIs show them with a type prefix (`ep_…`, `sub_…`, `evt_…`, `dlv_…`, `att_…`, `job_…`, `key_…`, `scn_…`) so ids are self-describing in logs and support requests.
* Every tenant-owned table has `tenant_id uuid not null`, and tenant-scoped indexes start with `tenant_id`.
* Timestamps are `timestamptz`, stored in UTC and truncated to PostgreSQL's microsecond precision.
* Column names are snake_case (EFCore.NamingConventions). Each schema keeps its own `__ef_migrations_history` table.
* Rows that several workers change (jobs, deliveries) are updated with conditional, set-based SQL or a row lock (`FOR UPDATE`), not load-modify-save.

## Schema `policy` (owned by the Gateway's Policy module)

| Table | Columns | Notes |
|---|---|---|
| `tenants` | `id`, `name`, `kind` (`standard` \| `sandbox`), `created_at`, `expires_at`, `disabled_at` | Check constraint: a sandbox must have `expires_at`. Sandboxes live 24 h and are purged hourly with their keys and audit rows. |
| `api_keys` | `id`, `tenant_id`, `name`, `prefix` (`char(12)`, unique), `secret_hash` (`bytea`, SHA-256, exactly 32 bytes), `scopes`, `created_at`, `expires_at`, `revoked_at`, `last_used_at`, `replaced_by_key_id` | The plaintext secret is shown once at creation and never stored. Rotation sets `expires_at` on the old key and links it to its replacement. |
| `tenant_policies` | `tenant_id` (PK), `rate_limit_per_sec`, `burst`, `daily_event_quota`, `max_payload_bytes`, `allowed_destinations` (`any_public` \| `simulator_only`), `updated_at` | Defaults per tenant kind (standard: 50/s, burst 100, 100,000 events a day, 256 KB; sandbox: 2/s, burst 20, 500 a day, 64 KB). |
| `audit_log` | `id`, `tenant_id`, `actor`, `action`, `target_type`, `target_id`, `occurred_at`, `ip_hash`, `details` (`jsonb`, no secrets) | Append-only. Written for tenant and sandbox creation, key create, rotate and revoke, and policy create and update. |

## Schema `webhooks` (owned by the Webhook Service)

| Table | Columns | Notes |
|---|---|---|
| `endpoints` | `id`, `tenant_id`, `url`, `description`, `enabled`, `signing_secret_encrypted` (`bytea`), `previous_signing_secret_encrypted`, `previous_secret_expires_at`, `timeout_ms`, `retry_policy` (`standard` \| `demo-fast`), `created_at`, `updated_at`, `deleted_at` | Signing secrets must be *readable* to sign, so they are encrypted (AES-256-GCM, key from configuration), not hashed. Soft delete. |
| `subscriptions` | `id`, `tenant_id`, `endpoint_id`, `event_type` (or `*`), `created_at` | Unique `(endpoint_id, event_type)`. At most 100 per endpoint. |
| `events` | `id`, `tenant_id`, `event_type`, `payload` (**`json`**), `payload_bytes`, `payload_sha256`, `idempotency_key`, `request_hash`, `occurred_at`, `accepted_at`, `is_sample` | Immutable after insert. Unique `(tenant_id, idempotency_key)` where the key is not null; the idempotency record lives on the event itself. `json`, not `jsonb`, so the payload is delivered byte-for-byte as received. |
| `deliveries` | `id`, `tenant_id`, `event_id`, `endpoint_id`, `state`, `attempt_count`, `last_applied_attempt`, `replay_generation`, `next_attempt_at`, `last_status_code`, `last_error`, `created_at`, `updated_at`, `completed_at` | Indexes `(tenant_id, state, created_at)` and `(tenant_id, created_at, id)` for the deliveries list. |
| `delivery_attempts` | `id`, `tenant_id`, `delivery_id`, `job_id`, `attempt_number`, `replay_generation`, `outcome` (`success` \| `retryable` \| `non_retryable` \| `unknown` \| `blocked` \| `skipped`), `status_code`, `duration_ms`, `error_kind`, `error_message`, `response_snippet` (at most 2 KB), `trace_id`, `started_at`, `finished_at`, `superseded` | Indexed by `(delivery_id, replay_generation, attempt_number)`. |
| `outbox` | `id`, `message_type`, `payload` (`json`), `trace_parent`, `created_at`, `published_at`, `publish_attempts`, `last_error` | Rows are claimed with `SKIP LOCKED` and marked only after the broker confirms. |
| `inbox` | `consumer`, `message_id`, `processed_at` | PK `(consumer, message_id)`. |

Event types have no table of their own: `GET /v1/event-types` derives them from a tenant's events and subscriptions.

## Schema `jobs` (owned by the Job Service)

| Table | Columns | Notes |
|---|---|---|
| `jobs` | `id`, `tenant_id`, `job_type` (`webhook.deliver`), `dedup_key` (unique), `delivery_id`, `endpoint_id`, `replay_generation`, `retry_policy`, `state`, `attempt_count`, `max_attempts`, `run_at`, `lease_owner`, `lease_expires_at`, `lease_token` (`bigint`), `cancel_requested_at`, `trace_parent`, `last_error`, `created_at`, `updated_at`, `completed_at` | Partial indexes: `(run_at) where state = 'queued'` drives claiming, `(lease_expires_at) where state = 'running'` drives recovery, `(endpoint_id) where state = 'running'` drives the per-endpoint limit. |
| `job_executions` | `id`, `tenant_id`, `job_id`, `attempt_number`, `worker_id`, `lease_token`, `started_at`, `finished_at`, `outcome`, `status_code`, `error_kind`, `error_message`, `superseded` | Append-only execution history, including `lease_expired` rows written by recovery. |
| `workers` | `id`, `host`, `version`, `started_at`, `last_heartbeat_at`, `active_jobs`, `state` (`running` \| `stopped`) | Heartbeat every 15 s; shown as unhealthy after two missed beats. |
| `outbox`, `inbox` | as in `webhooks` | |

## Schema `simulator` (owned by the Failure Simulator)

| Table | Columns | Notes |
|---|---|---|
| `scenarios` | `id`, `tenant_id`, `name`, `mode` (`always_ok` \| `always_fail` \| `fail_first_n` \| `flaky_percent` \| `slow` \| `timeout` \| `status_sequence`), `params` (`jsonb`), `verify_signature`, `signing_secret`, `received_count`, `created_at`, `expires_at` | Bounded parameters (delay at most 30 s, fail-first at most 20, at most 20 statuses in a sequence). The signing secret is never returned by the API. |
| `received_requests` | `id`, `scenario_id`, `tenant_id`, `sequence`, `webhook_id`, `received_at`, `signature_valid`, `responded_status`, `responded_after_ms`, `body_bytes` | Bodies are not stored, only sizes and verification results. Deleted with their scenario. |

## Retention

| Data | What happens today |
|---|---|
| Sandbox tenants, their keys, policies and audit rows | Purged hourly after the sandbox expires (24 h). |
| Simulator scenarios and their received requests | Purged hourly after the scenario expires. |
| Events, deliveries, attempts, jobs, executions, outbox and inbox rows | Kept. Retention jobs are not built (see [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md)). |
