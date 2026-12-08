import { Link, useParams } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Info } from "lucide-react";
import { ApiError } from "../../api/client";
import { getEvent } from "../../api/events";
import { queryKeys } from "../../api/queryKeys";
import type { EventDetail as EventDetailData } from "../../api/types";
import { IdChip } from "../../components/CopyButton";
import { JsonView } from "../../components/JsonView";
import { PageHeader } from "../../components/PageHeader";
import { EmptyState, ErrorState, LoadingState, Notice } from "../../components/States";
import { DeliveryStatePill, EventStatusPill, SampleBadge } from "../../components/StatusPill";
import { formatBytes, formatDateTime } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

export function EventDetail() {
  const { id = "" } = useParams();
  const { tenant } = useTenant();
  const query = useQuery({
    queryKey: queryKeys.event(tenant, id),
    queryFn: ({ signal }) => getEvent(id, signal),
    // Re-read while any delivery is still in flight, so states change on screen. Stops once all are final.
    refetchInterval: (q) => (q.state.data?.deliveries.some((d) => d.state === "pending" || d.state === "retrying") ? 3000 : false),
  });
  useDocumentTitle(query.data ? `Event ${query.data.eventType}` : "Event");

  if (query.isPending) return <LoadingState label="Loading event" />;
  if (query.isError) {
    const notFound = query.error instanceof ApiError && query.error.status === 404;
    return (
      <>
        <PageHeader title={notFound ? "Event not found" : "Event"} back={{ to: "/app/events", label: "Events" }} />
        {notFound ? (
          <EmptyState title="No event with this id">
            Check the id, or switch to the dev tenant that sent it. Ids from other tenants always return 404.
          </EmptyState>
        ) : (
          <ErrorState error={query.error} onRetry={() => void query.refetch()} />
        )}
      </>
    );
  }

  return <EventView event={query.data} onRefresh={() => void query.refetch()} refreshing={query.isFetching} />;
}

function EventView({ event, onRefresh, refreshing }: { event: EventDetailData; onRefresh: () => void; refreshing: boolean }) {
  const waiting = event.deliveries.some((d) => d.state === "pending" || d.state === "retrying");
  return (
    <>
      <PageHeader
        title={<span className="mono">{event.eventType}</span>}
        back={{ to: "/app/events", label: "Events" }}
        actions={
          <button type="button" className="btn btn-secondary" onClick={onRefresh} disabled={refreshing}>
            {refreshing ? "Refreshing…" : "Refresh"}
          </button>
        }
      />

      <section className="card" aria-labelledby="summary-title">
        <div className="card-header">
          <h2 id="summary-title" className="section-title">
            Summary
          </h2>
          {event.isSample && <SampleBadge />}
        </div>
        <dl className="kv">
          <dt>Event id</dt>
          <dd>
            <IdChip id={event.id} label="event id" />
          </dd>
          <dt>Status</dt>
          <dd className="btn-row">
            <EventStatusPill status={event.status} />
            <span className="caption muted">derived from its deliveries</span>
          </dd>
          <dt>Idempotency key</dt>
          <dd>{event.idempotencyKey ? <IdChip id={event.idempotencyKey} label="idempotency key" /> : <span className="muted">None</span>}</dd>
          <dt>Occurred</dt>
          <dd className="num">
            <time dateTime={event.occurredAt}>{formatDateTime(event.occurredAt)}</time>
          </dd>
          <dt>Accepted</dt>
          <dd className="num">
            <time dateTime={event.acceptedAt}>{formatDateTime(event.acceptedAt)}</time>
          </dd>
          <dt>Payload size</dt>
          <dd className="mono num">{formatBytes(event.payloadBytes)}</dd>
        </dl>
      </section>

      <section className="stack" aria-labelledby="payload-title">
        <h2 id="payload-title" className="section-title">
          Payload
        </h2>
        <JsonView value={event.payload} label="event payload" />
      </section>

      <section className="stack" aria-labelledby="deliveries-title">
        <h2 id="deliveries-title" className="section-title">
          Deliveries <span className="muted num">({event.deliveries.length})</span>
        </h2>
        {waiting && (
          <Notice tone="neutral" icon={<Info size={16} strokeWidth={1.5} aria-hidden="true" />}>
            Accepted is not delivered. Some deliveries are still in flight; this page refreshes every few seconds until
            they finish. Open a delivery to see each attempt.
          </Notice>
        )}
        {event.deliveries.length === 0 ? (
          <EmptyState title="No deliveries">
            No enabled endpoint was subscribed to {event.eventType} (or *) when this event was accepted, so it was
            stored without deliveries.
          </EmptyState>
        ) : (
          <div className="table-wrap responsive">
            <table className="table responsive">
              <caption className="visually-hidden">Deliveries of this event</caption>
              <thead>
                <tr>
                  <th scope="col">Delivery</th>
                  <th scope="col">Endpoint</th>
                  <th scope="col">State</th>
                  <th scope="col" className="num">
                    Attempts
                  </th>
                  <th scope="col" className="num">
                    Last status
                  </th>
                  <th scope="col">Created</th>
                  <th scope="col">Completed</th>
                </tr>
              </thead>
              <tbody>
                {event.deliveries.map((d) => (
                  <tr key={d.id}>
                    <td data-label="Delivery" className="min-w-0">
                      <Link to={`/app/deliveries/${d.id}`} className="mono caption">
                        {d.id}
                      </Link>
                    </td>
                    <td data-label="Endpoint" className="min-w-0">
                      <Link to={`/app/endpoints/${d.endpointId}`} className="mono caption truncate" title={d.endpointId}>
                        {d.endpointId}
                      </Link>
                    </td>
                    <td data-label="State">
                      <DeliveryStatePill state={d.state} />
                    </td>
                    <td data-label="Attempts" className="num mono">
                      {d.attemptCount}
                    </td>
                    <td data-label="Last status" className="num mono">
                      {d.lastStatusCode ?? "—"}
                    </td>
                    <td data-label="Created" className="num">
                      <time dateTime={d.createdAt}>{formatDateTime(d.createdAt)}</time>
                    </td>
                    <td data-label="Completed" className="num">
                      {d.completedAt ? <time dateTime={d.completedAt}>{formatDateTime(d.completedAt)}</time> : "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}
