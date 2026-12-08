// Types mirror the Webhook Service v1 contracts (src/Services/WebhookService/.../Api/Contracts.cs,
// EventContracts.cs). Keep them in sync with /openapi/v1.json.

export type RetryPolicy = "standard" | "demo-fast";

export const RETRY_POLICIES: readonly RetryPolicy[] = ["standard", "demo-fast"];

export interface Endpoint {
  id: string;
  url: string;
  description: string | null;
  enabled: boolean;
  timeoutMs: number;
  retryPolicy: RetryPolicy;
  createdAt: string;
  updatedAt: string;
  /** Only on create and rotate responses: the one time the plaintext signing secret is shown. */
  signingSecret?: string;
}

export interface CreateEndpointRequest {
  url: string;
  description?: string | null;
  timeoutMs?: number | null;
  retryPolicy?: RetryPolicy | null;
}

/** Partial update: omitted fields stay unchanged; an empty description clears it. */
export interface UpdateEndpointRequest {
  url?: string;
  description?: string;
  enabled?: boolean;
  timeoutMs?: number;
  retryPolicy?: RetryPolicy;
}

export interface Subscription {
  id: string;
  endpointId: string;
  eventType: string;
  createdAt: string;
}

/** A page of results. `nextCursor` fetches the next (older) page; null means there are no more. */
export interface Page<T> {
  data: T[];
  nextCursor: string | null;
}

export type DeliveryState = "pending" | "retrying" | "succeeded" | "failed" | "dead_lettered" | "cancelled";

/** Derived from the event's deliveries (ARCHITECTURE.md §8.1). */
export type EventStatus = "no_subscribers" | "in_progress" | "delivered" | "partially_failed" | "failed" | "cancelled";

export interface EventListItem {
  id: string;
  eventType: string;
  payloadBytes: number;
  occurredAt: string;
  acceptedAt: string;
  isSample: boolean;
}

export interface DeliverySummary {
  id: string;
  endpointId: string;
  state: DeliveryState;
  attemptCount: number;
  lastStatusCode: number | null;
  createdAt: string;
  completedAt: string | null;
}

export interface EventDetail {
  id: string;
  eventType: string;
  status: EventStatus;
  payload: unknown;
  payloadBytes: number;
  idempotencyKey: string | null;
  occurredAt: string;
  acceptedAt: string;
  isSample: boolean;
  deliveries: DeliverySummary[];
}

export interface CreateEventRequest {
  eventType: string;
  payload: unknown;
  occurredAt?: string;
}

export interface EventAccepted {
  id: string;
  eventType: string;
  acceptedAt: string;
  deliveries: { id: string; endpointId: string }[];
}

/** RFC 9457 Problem Details, as produced by ASP.NET Core (validation errors in `errors`). */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  errors?: Record<string, string[]>;
  [extension: string]: unknown;
}

export const DELIVERY_STATES: readonly DeliveryState[] = ["pending", "retrying", "succeeded", "failed", "dead_lettered", "cancelled"];

export interface Delivery {
  id: string;
  eventId: string;
  eventType: string;
  endpointId: string;
  endpointUrl: string;
  state: DeliveryState;
  attemptCount: number;
  replayGeneration: number;
  lastStatusCode: number | null;
  lastError: string | null;
  nextAttemptAt: string | null;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
}

/** success · retryable · unknown (lease expired mid-attempt) · non_retryable · blocked (outbound policy). */
export type AttemptOutcome = string;

export interface Attempt {
  id: string;
  replayGeneration: number;
  attemptNumber: number;
  outcome: AttemptOutcome;
  statusCode: number | null;
  durationMs: number;
  errorKind: string | null;
  errorMessage: string | null;
  responseSnippet: string | null;
  startedAt: string;
  finishedAt: string;
  superseded: boolean;
  traceId: string | null;
}

export interface DeliveryDetail {
  delivery: Delivery;
  attempts: Attempt[];
}

export type StatsWindow = "1h" | "24h" | "7d";

export const STATS_WINDOWS: readonly StatsWindow[] = ["1h", "24h", "7d"];

export interface SeriesPoint {
  bucket: string;
  attempts: number;
  succeeded: number;
  failed: number;
  p95Ms: number | null;
}

export interface StatsOverview {
  window: StatsWindow;
  since: string;
  generatedAt: string;
  eventsAccepted: number;
  deliveriesByState: Partial<Record<DeliveryState, number>>;
  attempts: { total: number; succeeded: number; retryable: number; failed: number };
  /** null = no finished deliveries in the window: show "no data", never 0 %. */
  deliverySuccessRate: number | null;
  firstAttemptSuccessRate: number | null;
  attemptLatencyMs: { p50: number | null; p95: number | null; p99: number | null };
  series: SeriesPoint[];
  topFailingEndpoints: { endpointId: string; url: string; failedAttempts: number; lastStatusCode: number | null }[];
}

export type JobState = "queued" | "running" | "succeeded" | "failed" | "dead_lettered" | "cancelled";

export const JOB_STATES: readonly JobState[] = ["queued", "running", "succeeded", "failed", "dead_lettered", "cancelled"];

export interface Job {
  id: string;
  deliveryId: string;
  replayGeneration: number;
  type: string;
  state: JobState;
  retryPolicy: string;
  attemptCount: number;
  maxAttempts: number;
  runAt: string;
  leaseOwner: string | null;
  leaseExpiresAt: string | null;
  leaseToken: number;
  cancelRequested: boolean;
  lastError: string | null;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
}

export interface JobExecution {
  attemptNumber: number;
  workerId: string;
  leaseToken: number;
  outcome: AttemptOutcome;
  statusCode: number | null;
  errorKind: string | null;
  errorMessage: string | null;
  startedAt: string;
  finishedAt: string;
  superseded: boolean;
}

export interface JobDetail {
  job: Job;
  executions: JobExecution[];
}

export interface Worker {
  id: string;
  host: string;
  version: string;
  startedAt: string;
  lastHeartbeatAt: string;
  activeJobs: number;
  state: string;
  healthy: boolean;
}

export interface QueueStats {
  generatedAt: string;
  dueNow: number;
  waitingForRetry: number;
  running: number;
  succeededLast24h: number;
  failedLast24h: number;
  deadLetteredLast24h: number;
  oldestDueWaitSeconds: number | null;
}

export type HealthStatus = "Healthy" | "Degraded" | "Unhealthy" | "Unreachable";
