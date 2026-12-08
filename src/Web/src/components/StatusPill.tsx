import type { DeliveryState, EventStatus, JobState } from "../api/types";

export type Tone = "succeeded" | "retrying" | "failed" | "pending" | "neutral";

const deliveryStates: Record<DeliveryState, { tone: Tone; label: string }> = {
  pending: { tone: "pending", label: "Pending" },
  retrying: { tone: "retrying", label: "Retrying" },
  succeeded: { tone: "succeeded", label: "Succeeded" },
  failed: { tone: "failed", label: "Failed" },
  dead_lettered: { tone: "failed", label: "Dead-lettered" },
  cancelled: { tone: "neutral", label: "Cancelled" },
};

const eventStatuses: Record<EventStatus, { tone: Tone; label: string }> = {
  no_subscribers: { tone: "neutral", label: "No subscribers" },
  in_progress: { tone: "pending", label: "In progress" },
  delivered: { tone: "succeeded", label: "Delivered" },
  partially_failed: { tone: "retrying", label: "Partially failed" },
  failed: { tone: "failed", label: "Failed" },
  cancelled: { tone: "neutral", label: "Cancelled" },
};

/** Colour, a square dot and a text label: colour is never the only signal (DESIGN_SYSTEM §2). */
export function Pill({ tone, children }: { tone: Tone; children: string }) {
  return (
    <span className="pill" data-tone={tone}>
      {children}
    </span>
  );
}

export function DeliveryStatePill({ state }: { state: DeliveryState }) {
  const info = deliveryStates[state] ?? { tone: "neutral" as const, label: state };
  return <Pill tone={info.tone}>{info.label}</Pill>;
}

export function EventStatusPill({ status }: { status: EventStatus }) {
  const info = eventStatuses[status] ?? { tone: "neutral" as const, label: status };
  return <Pill tone={info.tone}>{info.label}</Pill>;
}

const jobStates: Record<JobState, { tone: Tone; label: string }> = {
  queued: { tone: "pending", label: "Queued" },
  running: { tone: "retrying", label: "Running" },
  succeeded: { tone: "succeeded", label: "Succeeded" },
  failed: { tone: "failed", label: "Failed" },
  dead_lettered: { tone: "failed", label: "Dead-lettered" },
  cancelled: { tone: "neutral", label: "Cancelled" },
};

export function JobStatePill({ state }: { state: JobState }) {
  const info = jobStates[state] ?? { tone: "neutral" as const, label: state };
  return <Pill tone={info.tone}>{info.label}</Pill>;
}

const outcomes: Record<string, { tone: Tone; label: string }> = {
  success: { tone: "succeeded", label: "Success" },
  retryable: { tone: "retrying", label: "Retryable" },
  unknown: { tone: "retrying", label: "Unknown" },
  non_retryable: { tone: "failed", label: "Non-retryable" },
  blocked: { tone: "failed", label: "Blocked" },
};

/** Outcome of one delivery attempt or job execution (ARCHITECTURE §9.1). */
export function OutcomePill({ outcome }: { outcome: string }) {
  const info = outcomes[outcome] ?? { tone: "neutral" as const, label: outcome.replace(/_/g, " ") };
  return <Pill tone={info.tone}>{info.label}</Pill>;
}

export function outcomeTone(outcome: string): Tone {
  return outcomes[outcome]?.tone ?? "neutral";
}

export function EnabledPill({ enabled }: { enabled: boolean }) {
  return <Pill tone={enabled ? "succeeded" : "neutral"}>{enabled ? "Enabled" : "Disabled"}</Pill>;
}

export function SampleBadge() {
  return <span className="badge-sample">Sample data</span>;
}
