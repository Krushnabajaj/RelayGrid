import { useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Ban, CheckCircle2, RotateCcw } from "lucide-react";
import { ApiError, errorMessage } from "../../api/client";
import { cancelDelivery, getDelivery, replayDelivery } from "../../api/deliveries";
import { queryKeys } from "../../api/queryKeys";
import type { Delivery } from "../../api/types";
import { AttemptTimeline } from "../../components/AttemptTimeline";
import { IdChip } from "../../components/CopyButton";
import { PageHeader } from "../../components/PageHeader";
import { EmptyState, ErrorState, LoadingState, Notice } from "../../components/States";
import { DeliveryStatePill } from "../../components/StatusPill";
import { formatDateTime } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

const ACTIVE = new Set(["pending", "retrying"]);

/** While a delivery is still in flight, re-read it every few seconds so new attempts appear. Stops when final. */
export const LIVE_REFRESH_MS = 3000;

export function DeliveryDetail() {
  const { id = "" } = useParams();
  const { tenant } = useTenant();
  const query = useQuery({
    queryKey: queryKeys.delivery(tenant, id),
    queryFn: ({ signal }) => getDelivery(id, signal),
    refetchInterval: (q) => (q.state.data && ACTIVE.has(q.state.data.delivery.state) ? LIVE_REFRESH_MS : false),
  });
  useDocumentTitle(query.data ? `Delivery ${query.data.delivery.eventType}` : "Delivery");

  if (query.isPending) return <LoadingState label="Loading delivery" />;
  if (query.isError) {
    const notFound = query.error instanceof ApiError && query.error.status === 404;
    return (
      <>
        <PageHeader title={notFound ? "Delivery not found" : "Delivery"} back={{ to: "/app/deliveries", label: "Deliveries" }} />
        {notFound ? (
          <EmptyState title="No delivery with this id">Check the id, or switch to the dev tenant that owns it.</EmptyState>
        ) : (
          <ErrorState error={query.error} onRetry={() => void query.refetch()} />
        )}
      </>
    );
  }

  const { delivery, attempts } = query.data;
  return (
    <>
      <PageHeader
        title={
          <>
            Delivery <span className="mono">{delivery.eventType}</span>
          </>
        }
        back={{ to: "/app/deliveries", label: "Deliveries" }}
        lede={
          <>
            To <span className="mono break">{delivery.endpointUrl}</span>
          </>
        }
      />

      <Actions delivery={delivery} />

      <section className="card" aria-labelledby="summary-title">
        <div className="card-header">
          <h2 id="summary-title" className="section-title">
            Summary
          </h2>
          <DeliveryStatePill state={delivery.state} />
        </div>
        <dl className="kv">
          <dt>Delivery id</dt>
          <dd>
            <IdChip id={delivery.id} label="delivery id" />
          </dd>
          <dt>Event</dt>
          <dd>
            <Link to={`/app/events/${delivery.eventId}`} className="mono">
              {delivery.eventId}
            </Link>
          </dd>
          <dt>Endpoint</dt>
          <dd>
            <Link to={`/app/endpoints/${delivery.endpointId}`} className="mono break">
              {delivery.endpointUrl}
            </Link>
          </dd>
          <dt>Attempts</dt>
          <dd className="mono num">{delivery.attemptCount}</dd>
          <dt>Replay generation</dt>
          <dd className="mono num">{delivery.replayGeneration}</dd>
          <dt>Last status</dt>
          <dd className="mono">{delivery.lastStatusCode ?? "—"}</dd>
          {delivery.lastError && (
            <>
              <dt>Last error</dt>
              <dd>{delivery.lastError}</dd>
            </>
          )}
          {delivery.nextAttemptAt && (
            <>
              <dt>Next attempt</dt>
              <dd className="num">
                <time dateTime={delivery.nextAttemptAt}>{formatDateTime(delivery.nextAttemptAt)}</time>
              </dd>
            </>
          )}
          <dt>Created</dt>
          <dd className="num">
            <time dateTime={delivery.createdAt}>{formatDateTime(delivery.createdAt)}</time>
          </dd>
          <dt>Finished</dt>
          <dd className="num">{delivery.completedAt ? <time dateTime={delivery.completedAt}>{formatDateTime(delivery.completedAt)}</time> : "—"}</dd>
        </dl>
      </section>

      <section className="stack" aria-labelledby="timeline-title">
        <div className="card-header flush">
          <h2 id="timeline-title" className="section-title">
            Attempts
          </h2>
          {ACTIVE.has(delivery.state) && (
            <span className="caption muted" role="status">
              Refreshing every {LIVE_REFRESH_MS / 1000} s while in flight
            </span>
          )}
        </div>
        <div className="card">
          <AttemptTimeline attempts={attempts} state={delivery.state} nextAttemptAt={delivery.nextAttemptAt} />
        </div>
      </section>
    </>
  );
}

function Actions({ delivery }: { delivery: Delivery }) {
  const { tenant } = useTenant();
  const queryClient = useQueryClient();
  const [message, setMessage] = useState<string | null>(null);
  const [confirmCancel, setConfirmCancel] = useState(false);
  const confirmRef = useRef<HTMLButtonElement>(null);
  const replayable = delivery.state === "failed" || delivery.state === "dead_lettered";
  const cancellable = delivery.state === "pending" || delivery.state === "retrying";

  async function refresh() {
    await queryClient.invalidateQueries({ queryKey: queryKeys.delivery(tenant, delivery.id) });
    void queryClient.invalidateQueries({ queryKey: queryKeys.deliveries(tenant), refetchType: "none" });
  }

  const replay = useMutation({
    mutationFn: () => replayDelivery(delivery.id),
    onSuccess: async (d) => {
      setMessage(`Replayed: the delivery is ${d.state} again under replay generation ${d.replayGeneration}. A new job will pick it up.`);
      await refresh();
    },
  });
  const cancel = useMutation({
    mutationFn: () => cancelDelivery(delivery.id),
    onSuccess: async () => {
      setConfirmCancel(false);
      setMessage("Cancelled. No further attempts will be made.");
      await refresh();
    },
  });

  useEffect(() => {
    if (confirmCancel) confirmRef.current?.focus();
  }, [confirmCancel]);

  const error = replay.error ?? cancel.error;
  if (!replayable && !cancellable && !message && !error) return null;

  return (
    <div className="stack-sm">
      {(replayable || cancellable) && (
        <div className="btn-row">
          {replayable && (
            <button type="button" className="btn btn-primary" onClick={() => replay.mutate()} disabled={replay.isPending}>
              <RotateCcw size={16} strokeWidth={1.5} aria-hidden="true" /> {replay.isPending ? "Replaying…" : "Replay delivery"}
            </button>
          )}
          {cancellable && !confirmCancel && (
            <button type="button" className="btn btn-danger" onClick={() => setConfirmCancel(true)}>
              <Ban size={16} strokeWidth={1.5} aria-hidden="true" /> Cancel delivery…
            </button>
          )}
        </div>
      )}
      {cancellable && confirmCancel && (
        <div className="confirm-panel stack-sm" role="group" aria-label="Confirm cancellation">
          <p className="ui-text strong">Stop retrying this delivery? A running attempt finishes first; no new attempts start.</p>
          <div className="btn-row">
            <button ref={confirmRef} type="button" className="btn btn-danger-solid" onClick={() => cancel.mutate()} disabled={cancel.isPending}>
              {cancel.isPending ? "Cancelling…" : "Yes, cancel"}
            </button>
            <button type="button" className="btn btn-ghost" onClick={() => setConfirmCancel(false)} disabled={cancel.isPending}>
              Keep retrying
            </button>
          </div>
        </div>
      )}
      <div aria-live="polite">
        {message && (
          <Notice tone="succeeded" icon={<CheckCircle2 size={16} strokeWidth={1.5} aria-hidden="true" />}>
            {message}
          </Notice>
        )}
      </div>
      {error && (
        <Notice tone="failed" role="alert" title={error instanceof ApiError && error.problem?.title ? error.problem.title : "That did not work"}>
          {errorMessage(error)}
        </Notice>
      )}
    </div>
  );
}
