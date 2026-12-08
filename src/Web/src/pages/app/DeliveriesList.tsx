import { useEffect, useState, type FormEvent } from "react";
import { Link, useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { ApiError } from "../../api/client";
import { listDeliveries } from "../../api/deliveries";
import { queryKeys } from "../../api/queryKeys";
import { DELIVERY_STATES, type DeliveryState } from "../../api/types";
import { Field } from "../../components/Field";
import { PageHeader } from "../../components/PageHeader";
import { Pager } from "../../components/Pager";
import { EmptyState, ErrorState, LoadingState } from "../../components/States";
import { DeliveryStatePill } from "../../components/StatusPill";
import { formatDateTime, formatRelative } from "../../lib/format";
import { useCursorPager } from "../../lib/useCursorPager";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

export const DELIVERIES_PAGE_SIZE = 25;

const stateLabels: Record<DeliveryState, string> = {
  pending: "Pending",
  retrying: "Retrying",
  succeeded: "Succeeded",
  failed: "Failed",
  dead_lettered: "Dead-lettered",
  cancelled: "Cancelled",
};

function parseStates(value: string | null): DeliveryState[] {
  return (value ?? "")
    .split(",")
    .map((s) => s.trim())
    .filter((s): s is DeliveryState => (DELIVERY_STATES as readonly string[]).includes(s));
}

export function DeliveriesList() {
  useDocumentTitle("Deliveries");
  const { tenant } = useTenant();
  const [params, setParams] = useSearchParams();
  const states = parseStates(params.get("state"));
  const endpointId = params.get("endpointId")?.trim() || null;
  const eventId = params.get("eventId")?.trim() || null;
  const filterKey = params.toString();

  const [draftEndpoint, setDraftEndpoint] = useState(endpointId ?? "");
  const [draftEvent, setDraftEvent] = useState(eventId ?? "");
  const pager = useCursorPager();
  const { reset } = pager;

  useEffect(() => {
    reset();
    setDraftEndpoint(endpointId ?? "");
    setDraftEvent(eventId ?? "");
  }, [filterKey, reset, endpointId, eventId]);

  const query = useQuery({
    queryKey: queryKeys.deliveryPage(tenant, filterKey, pager.cursor, DELIVERIES_PAGE_SIZE),
    queryFn: ({ signal }) =>
      listDeliveries({ states, endpointId, eventId, cursor: pager.cursor, limit: DELIVERIES_PAGE_SIZE }, signal),
    placeholderData: keepPreviousData,
  });

  const fieldErrors = query.error instanceof ApiError && query.error.status === 400 ? query.error.fieldErrors : {};
  const filtered = states.length > 0 || endpointId || eventId;

  function update(next: { states?: DeliveryState[]; endpointId?: string | null; eventId?: string | null }) {
    const s = next.states ?? states;
    const ep = next.endpointId === undefined ? endpointId : next.endpointId;
    const ev = next.eventId === undefined ? eventId : next.eventId;
    const p: Record<string, string> = {};
    if (s.length > 0) p.state = s.join(",");
    if (ep) p.endpointId = ep;
    if (ev) p.eventId = ev;
    setParams(p);
  }

  function toggleState(state: DeliveryState) {
    update({ states: states.includes(state) ? states.filter((s) => s !== state) : [...states, state] });
  }

  function applyIds(event: FormEvent) {
    event.preventDefault();
    update({ endpointId: draftEndpoint.trim() || null, eventId: draftEvent.trim() || null });
  }

  return (
    <>
      <PageHeader
        title="Deliveries"
        lede="One delivery per event and subscribed endpoint, newest first. Open one to see every attempt, replay a failure or cancel a retry."
      />

      <section className="card stack" aria-label="Filter deliveries">
        <fieldset className="chip-group">
          <legend className="label">State</legend>
          {DELIVERY_STATES.map((s) => (
            <label key={s} className="chip">
              <input type="checkbox" checked={states.includes(s)} onChange={() => toggleState(s)} />
              <span>{stateLabels[s]}</span>
            </label>
          ))}
        </fieldset>
        <form className="inline-form" onSubmit={applyIds} noValidate>
          <Field label="Endpoint id" optional errors={fieldErrors.endpointId}>
            <input className="input mono" value={draftEndpoint} onChange={(e) => setDraftEndpoint(e.target.value)} placeholder="ep_…" spellCheck={false} autoComplete="off" />
          </Field>
          <Field label="Event id" optional errors={fieldErrors.eventId}>
            <input className="input mono" value={draftEvent} onChange={(e) => setDraftEvent(e.target.value)} placeholder="evt_…" spellCheck={false} autoComplete="off" />
          </Field>
          <div className="btn-row inline-submit">
            <button type="submit" className="btn btn-secondary">
              Apply
            </button>
            {filtered && (
              <button type="button" className="btn btn-ghost" onClick={() => setParams({})}>
                Clear all
              </button>
            )}
          </div>
        </form>
      </section>

      {query.isPending ? (
        <LoadingState label="Loading deliveries" />
      ) : query.isError && Object.keys(fieldErrors).length === 0 ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : query.isError ? null : query.data.data.length === 0 && !pager.hasNewer ? (
        filtered ? (
          <EmptyState title="No deliveries match these filters">Clear a filter to widen the search.</EmptyState>
        ) : (
          <EmptyState
            title="No deliveries yet"
            action={
              <Link to="/app/events/send" className="btn btn-secondary">
                Send a test event
              </Link>
            }
          >
            A delivery is created when an event matches an enabled endpoint's subscription.
          </EmptyState>
        )
      ) : (
        <div>
          <div className="table-wrap responsive" aria-busy={query.isFetching}>
            <table className="table responsive">
              <caption className="visually-hidden">Deliveries, newest first</caption>
              <thead>
                <tr>
                  <th scope="col">Delivery</th>
                  <th scope="col">State</th>
                  <th scope="col">Event</th>
                  <th scope="col">Endpoint</th>
                  <th scope="col" className="num">
                    Attempts
                  </th>
                  <th scope="col" className="num">
                    Last status
                  </th>
                  <th scope="col">Next / finished</th>
                </tr>
              </thead>
              <tbody>
                {query.data.data.map((d) => (
                  <tr key={d.id}>
                    <td data-label="Delivery" className="min-w-0">
                      <Link to={`/app/deliveries/${d.id}`} className="mono caption cell-url cell-id" title={d.id}>
                        {d.id}
                      </Link>
                    </td>
                    <td data-label="State">
                      <DeliveryStatePill state={d.state} />
                    </td>
                    <td data-label="Event" className="nowrap">
                      <Link to={`/app/events/${d.eventId}`} className="mono">
                        {d.eventType}
                      </Link>
                    </td>
                    <td data-label="Endpoint" className="min-w-0">
                      <Link to={`/app/endpoints/${d.endpointId}`} className="mono caption cell-url" title={d.endpointUrl}>
                        {d.endpointUrl}
                      </Link>
                    </td>
                    <td data-label="Attempts" className="num mono">
                      {d.attemptCount}
                    </td>
                    <td data-label="Last status" className="num mono">
                      {d.lastStatusCode ?? "-"}
                    </td>
                    <td data-label="Next / finished" className="num">
                      {d.completedAt ? (
                        <time dateTime={d.completedAt} title={formatDateTime(d.completedAt)}>
                          {formatRelative(d.completedAt)}
                        </time>
                      ) : d.nextAttemptAt ? (
                        <span>
                          next <time dateTime={d.nextAttemptAt}>{formatDateTime(d.nextAttemptAt)}</time>
                        </span>
                      ) : (
                        <span className="muted">waiting</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            pageNumber={pager.pageNumber}
            hasNewer={pager.hasNewer}
            nextCursor={query.data.nextCursor}
            onNewer={pager.newer}
            onOlder={pager.older}
            busy={query.isFetching}
          />
        </div>
      )}
    </>
  );
}
