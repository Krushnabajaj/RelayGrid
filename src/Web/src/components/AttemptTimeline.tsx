import { useEffect, useRef } from "react";
import { CircleCheck, CircleHelp, CircleX, Clock, RotateCcw, ShieldX, type LucideIcon } from "lucide-react";
import type { Attempt, DeliveryState } from "../api/types";
import { formatDateTime } from "../lib/format";
import { IdChip } from "./CopyButton";
import { OutcomePill, outcomeTone } from "./StatusPill";

const icons: Record<string, LucideIcon> = {
  success: CircleCheck,
  retryable: RotateCcw,
  unknown: CircleHelp,
  non_retryable: CircleX,
  blocked: ShieldX,
};

interface AttemptTimelineProps {
  attempts: Attempt[];
  state: DeliveryState;
  nextAttemptAt: string | null;
}

/**
 * Vertical attempt history (DESIGN_SYSTEM §5): mono timestamp, then what happened and why. Each outcome has an
 * icon and a label, so colour is never the only signal. A scheduled retry is drawn dashed. New attempts fade in
 * (the one signature motion, off under reduced motion).
 */
export function AttemptTimeline({ attempts, state, nextAttemptAt }: AttemptTimelineProps) {
  const seen = useRef<Set<string> | null>(null);
  const firstRender = seen.current === null;
  if (seen.current === null) seen.current = new Set(attempts.map((a) => a.id));
  const isNew = (id: string) => !firstRender && !seen.current!.has(id);
  // Record after the commit, so an attempt animates once: the first render that shows it.
  useEffect(() => {
    attempts.forEach((a) => seen.current!.add(a.id));
  }, [attempts]);

  const generations = [...new Set(attempts.map((a) => a.replayGeneration))].sort((a, b) => a - b);
  const scheduled = (state === "retrying" || state === "pending") && nextAttemptAt;
  const lastNumber = attempts.filter((a) => !a.superseded).at(-1)?.attemptNumber ?? 0;

  if (attempts.length === 0 && !scheduled) {
    return (
      <p className="ui-text muted">
        No attempts yet. {state === "pending" ? "The worker picks pending deliveries up within seconds while the Job Service is running." : ""}
      </p>
    );
  }

  return (
    <div className="stack">
      {generations.map((generation) => (
        <div key={generation} className="stack-sm">
          {generations.length > 1 && (
            <p className="label">{generation === 0 ? "Original delivery" : `Replay ${generation}`}</p>
          )}
          <ol className="timeline">
            {attempts
              .filter((a) => a.replayGeneration === generation)
              .map((a) => {
                const Icon = icons[a.outcome] ?? CircleHelp;
                return (
                  <li key={a.id} className={`timeline-item${isNew(a.id) ? " timeline-new" : ""}`} data-tone={outcomeTone(a.outcome)}>
                    <span className="timeline-marker" aria-hidden="true">
                      <Icon size={16} strokeWidth={1.5} />
                    </span>
                    <div className="timeline-body">
                      <p className="timeline-head">
                        <time className="mono caption num" dateTime={a.finishedAt}>
                          {formatDateTime(a.finishedAt)}
                        </time>
                        <span className="strong ui-text">Attempt {a.attemptNumber}</span>
                        <OutcomePill outcome={a.outcome} />
                        {a.statusCode !== null && <span className="tag">HTTP {a.statusCode}</span>}
                        <span className="caption muted num">{a.durationMs.toLocaleString()} ms</span>
                        {a.superseded && (
                          <span className="badge-sample" title="Recorded by a worker that had lost its lease; not counted">
                            Superseded
                          </span>
                        )}
                      </p>
                      {(a.errorKind || a.errorMessage) && (
                        <p className="ui-text">
                          {a.errorKind && <span className="mono caption">{a.errorKind}: </span>}
                          {a.errorMessage}
                        </p>
                      )}
                      {a.responseSnippet && (
                        <details className="snippet">
                          <summary className="caption">Response body (first bytes)</summary>
                          <pre className="mono caption">{a.responseSnippet}</pre>
                        </details>
                      )}
                      {a.traceId && (
                        <p className="caption muted">
                          Trace <IdChip id={a.traceId} label="trace id" />
                        </p>
                      )}
                    </div>
                  </li>
                );
              })}
            {scheduled && generation === generations[generations.length - 1] && (
              <ScheduledItem number={lastNumber + 1} at={nextAttemptAt} />
            )}
          </ol>
        </div>
      ))}
      {generations.length === 0 && scheduled && (
        <ol className="timeline">
          <ScheduledItem number={1} at={nextAttemptAt} />
        </ol>
      )}
    </div>
  );
}

function ScheduledItem({ number, at }: { number: number; at: string }) {
  return (
    <li className="timeline-item timeline-future" data-tone="pending">
      <span className="timeline-marker" aria-hidden="true">
        <Clock size={16} strokeWidth={1.5} />
      </span>
      <div className="timeline-body">
        <p className="timeline-head">
          <time className="mono caption num" dateTime={at}>
            {formatDateTime(at)}
          </time>
          <span className="ui-text">Attempt {number} scheduled</span>
        </p>
      </div>
    </li>
  );
}
