import { useEffect, useId, useState, type FormEvent } from "react";
import { Link, useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Send } from "lucide-react";
import { ApiError } from "../../api/client";
import { listEvents } from "../../api/events";
import { queryKeys } from "../../api/queryKeys";
import { IdChip } from "../../components/CopyButton";
import { PageHeader } from "../../components/PageHeader";
import { Pager } from "../../components/Pager";
import { EmptyState, ErrorState, LoadingState } from "../../components/States";
import { SampleBadge } from "../../components/StatusPill";
import { formatBytes, formatDateTime } from "../../lib/format";
import { useCursorPager } from "../../lib/useCursorPager";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

export const EVENTS_PAGE_SIZE = 25;

export function EventsList() {
  useDocumentTitle("Events");
  const { tenant } = useTenant();
  const [params, setParams] = useSearchParams();
  const type = params.get("type")?.trim() || null;
  const [draft, setDraft] = useState(type ?? "");
  const pager = useCursorPager();
  const inputId = useId();
  const errorId = useId();
  const { reset } = pager;

  // A new filter starts again from the newest page.
  useEffect(() => {
    reset();
    setDraft(type ?? "");
  }, [type, reset]);

  const query = useQuery({
    queryKey: queryKeys.eventPage(tenant, type, pager.cursor, EVENTS_PAGE_SIZE),
    queryFn: ({ signal }) => listEvents({ limit: EVENTS_PAGE_SIZE, cursor: pager.cursor, eventType: type }, signal),
    placeholderData: keepPreviousData,
  });

  const filterError =
    query.error instanceof ApiError && query.error.status === 400 ? query.error.fieldErrors.eventType : undefined;

  function applyFilter(event: FormEvent) {
    event.preventDefault();
    const value = draft.trim();
    setParams(value ? { type: value } : {});
  }

  return (
    <>
      <PageHeader
        title="Events"
        lede="Every event this tenant sent, newest first. Events are immutable once accepted."
        actions={
          <Link to="/app/events/send" className="btn btn-primary">
            <Send size={16} strokeWidth={1.5} aria-hidden="true" /> Send test event
          </Link>
        }
      />

      <form className="inline-form card" onSubmit={applyFilter} role="search" aria-label="Filter events">
        <div className="field">
          <label htmlFor={inputId}>Event type</label>
          <input
            id={inputId}
            className="input mono"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            placeholder="invoice.paid"
            autoComplete="off"
            spellCheck={false}
            aria-invalid={filterError ? true : undefined}
            aria-describedby={filterError ? errorId : undefined}
          />
          {filterError && (
            <p id={errorId} className="field-error">
              {filterError.join(" ")}
            </p>
          )}
        </div>
        <div className="btn-row inline-submit">
          <button type="submit" className="btn btn-secondary">
            Filter
          </button>
          {type && (
            <button type="button" className="btn btn-ghost" onClick={() => setParams({})}>
              Clear
            </button>
          )}
        </div>
      </form>

      {query.isPending ? (
        <LoadingState label="Loading events" />
      ) : query.isError && !filterError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : query.isError ? null : query.data.data.length === 0 && !pager.hasNewer ? (
        type ? (
          <EmptyState title={`No ${type} events`}>The filter matches the exact event type. Clear it to see every event.</EmptyState>
        ) : (
          <EmptyState
            title="No events yet"
            action={
              <Link to="/app/events/send" className="btn btn-secondary">
                Send a test event
              </Link>
            }
          >
            Events appear here once your application (or this dashboard) sends them to POST /v1/events.
          </EmptyState>
        )
      ) : (
        <div>
          <div className="table-wrap responsive" aria-busy={query.isFetching}>
            <table className="table responsive">
              <caption className="visually-hidden">
                Events{type ? ` of type ${type}` : ""}, newest first
              </caption>
              <thead>
                <tr>
                  <th scope="col">Type</th>
                  <th scope="col">Event id</th>
                  <th scope="col" className="num">
                    Size
                  </th>
                  <th scope="col">Occurred</th>
                  <th scope="col">Accepted</th>
                </tr>
              </thead>
              <tbody>
                {query.data.data.map((e) => (
                  <tr key={e.id}>
                    <td data-label="Type" className="nowrap">
                      <span className="stack-tight">
                        <Link to={`/app/events/${e.id}`} className="mono">
                          {e.eventType}
                        </Link>
                        {e.isSample && <SampleBadge />}
                      </span>
                    </td>
                    <td data-label="Event id" className="min-w-0">
                      <IdChip id={e.id} label="event id" />
                    </td>
                    <td data-label="Size" className="num mono">
                      {formatBytes(e.payloadBytes)}
                    </td>
                    <td data-label="Occurred" className="num">
                      <time dateTime={e.occurredAt}>{formatDateTime(e.occurredAt)}</time>
                    </td>
                    <td data-label="Accepted" className="num">
                      <time dateTime={e.acceptedAt}>{formatDateTime(e.acceptedAt)}</time>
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
