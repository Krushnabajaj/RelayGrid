import type { ReactNode } from "react";
import { Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Clock, Plus, Send } from "lucide-react";
import { ApiError } from "../../api/client";
import { countEndpoints } from "../../api/endpoints";
import { listEvents } from "../../api/events";
import { queryKeys } from "../../api/queryKeys";
import { getQueueStats, getStatsOverview } from "../../api/stats";
import { DELIVERY_STATES, STATS_WINDOWS } from "../../api/types";
import { PageHeader } from "../../components/PageHeader";
import { Segmented } from "../../components/Segmented";
import { EmptyState, ErrorState, LoadingState } from "../../components/States";
import { DeliveryStatePill, SampleBadge } from "../../components/StatusPill";
import { useTenant } from "../../lib/TenantContext";
import { formatBytes, formatRelative } from "../../lib/format";
import { useDocumentTitle } from "../../lib/useDocumentTitle";
import { formatLatency, formatPercent, useStatsWindow, windowLabel } from "../../lib/useStatsWindow";
import { formatWait } from "./Jobs";

export function Kpi({ label, children, footer }: { label: string; children: ReactNode; footer?: ReactNode }) {
  return (
    <div className="card stack-sm">
      <p className="label">{label}</p>
      <div className="kpi-value">{children}</div>
      {footer && <p className="caption muted">{footer}</p>}
    </div>
  );
}

export function Overview() {
  useDocumentTitle("Overview");
  const { tenant } = useTenant();
  const [window, setWindow] = useStatsWindow();

  const stats = useQuery({ queryKey: queryKeys.stats(tenant, window), queryFn: ({ signal }) => getStatsOverview(window, signal) });
  const queue = useQuery({ queryKey: queryKeys.queue(tenant), queryFn: ({ signal }) => getQueueStats(signal), retry: false });
  const endpoints = useQuery({ queryKey: queryKeys.endpointCount(tenant), queryFn: ({ signal }) => countEndpoints(1, signal) });
  const recent = useQuery({
    queryKey: queryKeys.eventPage(tenant, null, null, 5),
    queryFn: ({ signal }) => listEvents({ limit: 5 }, signal),
  });

  const s = stats.data;
  // One clear error instead of four when the Webhook Service itself is not running.
  const webhookServiceDown = stats.error instanceof ApiError && stats.error.isUnreachable;

  return (
    <>
      <PageHeader
        title="Overview"
        lede={
          <>
            Computed by the services from stored events, deliveries and attempts for tenant <code>{tenant}</code>.
            Nothing here is sampled or simulated.
          </>
        }
        actions={
          <Link to="/app/events/send" className="btn btn-primary">
            <Send size={16} strokeWidth={1.5} aria-hidden="true" /> Send test event
          </Link>
        }
      />

      {webhookServiceDown ? (
        <ErrorState
          error={stats.error}
          onRetry={() => {
            void stats.refetch();
            void queue.refetch();
            void recent.refetch();
            void endpoints.refetch();
          }}
        />
      ) : null}

      {!webhookServiceDown && (
        <>
          <div className="toolbar">
            <Segmented label="Time window" value={window} options={STATS_WINDOWS} onChange={setWindow} format={(w) => windowLabel[w]} />
            {s && <span className="caption muted">Updated {formatRelative(s.generatedAt)}</span>}
          </div>

          {stats.isPending ? (
            <LoadingState label="Loading stats" />
          ) : stats.isError ? (
            <ErrorState error={stats.error} onRetry={() => void stats.refetch()} />
          ) : (
            <>
              <div className="kpi-grid">
                <Kpi label="Events accepted" footer={windowLabel[window]}>
                  <span className="num">{s!.eventsAccepted.toLocaleString()}</span>
                </Kpi>
                <Kpi
                  label="Delivery success"
                  footer={s!.deliverySuccessRate === null ? "No delivery finished in this window" : "Of deliveries that finished in this window"}
                >
                  <span className={s!.deliverySuccessRate === null ? "muted kpi-empty" : "num"}>{formatPercent(s!.deliverySuccessRate)}</span>
                </Kpi>
                <Kpi label="First-attempt success" footer={s!.firstAttemptSuccessRate === null ? "No delivery finished in this window" : "Succeeded without a retry"}>
                  <span className={s!.firstAttemptSuccessRate === null ? "muted kpi-empty" : "num"}>{formatPercent(s!.firstAttemptSuccessRate)}</span>
                </Kpi>
                <Kpi label="Attempt latency p95" footer={s!.attempts.total === 0 ? "No attempts in this window" : `${s!.attempts.total.toLocaleString()} attempts`}>
                  <span className={s!.attempts.total === 0 ? "muted kpi-empty" : "num"}>
                    {formatLatency(s!.attempts.total === 0 ? null : s!.attemptLatencyMs.p95)}
                  </span>
                </Kpi>
              </div>

              <section className="card" aria-labelledby="states-title">
                <div className="card-header">
                  <h2 id="states-title" className="section-title">
                    Deliveries created · {windowLabel[window].toLowerCase()}
                  </h2>
                  <Link to="/app/deliveries" className="ui-text">
                    All deliveries →
                  </Link>
                </div>
                <ul className="state-counts">
                  {DELIVERY_STATES.map((state) => (
                    <li key={state}>
                      <Link to={`/app/deliveries?state=${state}`} className="state-count">
                        <DeliveryStatePill state={state} />
                        <span className="stat-value num">{(s!.deliveriesByState[state] ?? 0).toLocaleString()}</span>
                      </Link>
                    </li>
                  ))}
                </ul>
              </section>

              {s!.topFailingEndpoints.length > 0 && (
                <section className="card" aria-labelledby="failing-title">
                  <div className="card-header">
                    <h2 id="failing-title" className="section-title">
                      Endpoints with the most failed attempts
                    </h2>
                    <Link to={`/app/observability${window === "24h" ? "" : `?window=${window}`}`} className="ui-text">
                      Observability →
                    </Link>
                  </div>
                  <FailingEndpoints rows={s!.topFailingEndpoints} />
                </section>
              )}
            </>
          )}

          <section className="card" aria-labelledby="queue-title">
            <div className="card-header">
              <h2 id="queue-title" className="section-title">
                Job queue
              </h2>
              <Link to="/app/jobs" className="ui-text">
                Jobs and workers →
              </Link>
            </div>
            {queue.isPending ? (
              <LoadingState label="Loading queue" />
            ) : queue.isError ? (
              <ErrorState error={queue.error} onRetry={() => void queue.refetch()} title="Can't reach the Job Service" />
            ) : (
              <dl className="kv">
                <dt>Due now</dt>
                <dd className="num mono">{queue.data.dueNow}</dd>
                <dt>Waiting for retry</dt>
                <dd className="num mono">{queue.data.waitingForRetry}</dd>
                <dt>Running</dt>
                <dd className="num mono">{queue.data.running}</dd>
                <dt>Oldest due wait</dt>
                <dd className="num mono">{formatWait(queue.data.oldestDueWaitSeconds)}</dd>
              </dl>
            )}
          </section>

          {endpoints.data && endpoints.data.total === 0 && (
            <EmptyState
              title="No endpoints yet"
              action={
                <Link to="/app/endpoints/new" className="btn btn-secondary">
                  <Plus size={16} strokeWidth={1.5} aria-hidden="true" /> Add an endpoint
                </Link>
              }
            >
              Register a URL you own and subscribe it to event types. Events sent before any endpoint exists are stored with
              no deliveries.
            </EmptyState>
          )}

          <section className="card" aria-labelledby="recent-title">
            <div className="card-header">
              <h2 id="recent-title" className="section-title">
                Recent events
              </h2>
              <Link to="/app/events" className="ui-text">
                All events →
              </Link>
            </div>
            {recent.isPending ? (
              <LoadingState label="Loading events" />
            ) : recent.isError ? (
              <ErrorState error={recent.error} onRetry={() => void recent.refetch()} />
            ) : recent.data.data.length === 0 ? (
              <EmptyState
                title="No events yet"
                action={
                  <Link to="/app/events/send" className="btn btn-secondary">
                    Send a test event
                  </Link>
                }
              >
                Send one from the dashboard or with POST /v1/events.
              </EmptyState>
            ) : (
              <ul className="recent-list">
                {recent.data.data.map((e) => (
                  <li key={e.id}>
                    <Link to={`/app/events/${e.id}`} className="mono ui-text truncate">
                      {e.eventType}
                    </Link>
                    <span className="mono caption muted truncate">{e.id}</span>
                    <span className="caption muted num">
                      {formatBytes(e.payloadBytes)} · <Clock size={12} strokeWidth={1.5} aria-hidden="true" />{" "}
                      <time dateTime={e.acceptedAt}>{formatRelative(e.acceptedAt)}</time>
                    </span>
                    {e.isSample && <SampleBadge />}
                  </li>
                ))}
              </ul>
            )}
          </section>

          <section className="card stack-sm" aria-labelledby="try-title">
            <h2 id="try-title" className="section-title">
              See a failure recover
            </h2>
            <p className="muted ui-text">
              The guided demo makes a Simulator receiver fail twice, then shows RelayGrid retrying until it is accepted.
            </p>
            <div>
              <Link to="/app/demo" className="btn btn-secondary">
                Run the guided demo
              </Link>
            </div>
          </section>
        </>
      )}
    </>
  );
}

export function FailingEndpoints({ rows }: { rows: { endpointId: string; url: string; failedAttempts: number; lastStatusCode: number | null }[] }) {
  return (
    <div className="table-wrap responsive">
      <table className="table responsive">
        <caption className="visually-hidden">Endpoints with the most failed attempts</caption>
        <thead>
          <tr>
            <th scope="col">Endpoint</th>
            <th scope="col" className="num">
              Failed attempts
            </th>
            <th scope="col" className="num">
              Last status
            </th>
            <th scope="col">Deliveries</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.endpointId}>
              <td data-label="Endpoint" className="min-w-0">
                <Link to={`/app/endpoints/${r.endpointId}`} className="mono caption cell-url" title={r.url}>
                  {r.url}
                </Link>
              </td>
              <td data-label="Failed" className="num mono">
                {r.failedAttempts.toLocaleString()}
              </td>
              <td data-label="Last status" className="num mono">
                {r.lastStatusCode ?? "—"}
              </td>
              <td data-label="Deliveries">
                <Link to={`/app/deliveries?endpointId=${r.endpointId}&state=failed,dead_lettered,retrying`} className="caption">
                  Failing deliveries →
                </Link>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
