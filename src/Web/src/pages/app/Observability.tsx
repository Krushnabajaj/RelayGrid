import { useQuery } from "@tanstack/react-query";
import { queryKeys } from "../../api/queryKeys";
import { getStatsOverview } from "../../api/stats";
import { STATS_WINDOWS } from "../../api/types";
import { AttemptsChart, fillBuckets } from "../../components/AttemptsChart";
import { PageHeader } from "../../components/PageHeader";
import { Segmented } from "../../components/Segmented";
import { EmptyState, ErrorState, LoadingState } from "../../components/States";
import { useTenant } from "../../lib/TenantContext";
import { formatRelative } from "../../lib/format";
import { useDocumentTitle } from "../../lib/useDocumentTitle";
import { formatLatency, formatPercent, useStatsWindow, windowLabel } from "../../lib/useStatsWindow";
import { FailingEndpoints, Kpi } from "./Overview";

export function Observability() {
  useDocumentTitle("Observability");
  const { tenant } = useTenant();
  const [window, setWindow] = useStatsWindow();
  const stats = useQuery({ queryKey: queryKeys.stats(tenant, window), queryFn: ({ signal }) => getStatsOverview(window, signal) });
  const s = stats.data;

  return (
    <>
      <PageHeader
        title="Observability"
        lede="Delivery attempts, outcomes and latency from RelayGrid's own records (superseded attempts excluded). Traces, metrics and logs go to Grafana when the stack runs with --observability."
      />
      <div className="toolbar">
        <Segmented label="Time window" value={window} options={STATS_WINDOWS} onChange={setWindow} format={(w) => windowLabel[w]} />
        {s && <span className="caption muted">Updated {formatRelative(s.generatedAt)}</span>}
      </div>

      {stats.isPending ? (
        <LoadingState label="Loading stats" />
      ) : stats.isError ? (
        <ErrorState error={stats.error} onRetry={() => void stats.refetch()} />
      ) : s!.attempts.total === 0 ? (
        <EmptyState title={`No delivery attempts · ${windowLabel[window].toLowerCase()}`}>
          Attempts appear once the Job Service delivers events to subscribed endpoints. Try a wider window, or send a
          test event to an endpoint.
        </EmptyState>
      ) : (
        <>
          <div className="kpi-grid">
            <Kpi label="Attempts" footer={`${s!.attempts.succeeded.toLocaleString()} succeeded`}>
              <span className="num">{s!.attempts.total.toLocaleString()}</span>
            </Kpi>
            <Kpi label="Retryable failures" footer="5xx, 408/425/429, timeouts, unknown outcomes">
              <span className="num">{s!.attempts.retryable.toLocaleString()}</span>
            </Kpi>
            <Kpi label="Non-retryable failures" footer="Most 4xx, redirects, blocked destinations">
              <span className="num">{s!.attempts.failed.toLocaleString()}</span>
            </Kpi>
            <Kpi label="Delivery success" footer={s!.deliverySuccessRate === null ? "No delivery finished in this window" : `First attempt: ${formatPercent(s!.firstAttemptSuccessRate)}`}>
              <span className={s!.deliverySuccessRate === null ? "muted kpi-empty" : "num"}>{formatPercent(s!.deliverySuccessRate)}</span>
            </Kpi>
          </div>

          <section className="card">
            <AttemptsChart buckets={fillBuckets(s!.series, window, s!.since, s!.generatedAt)} window={window} />
          </section>

          <section className="card" aria-labelledby="latency-title">
            <h2 id="latency-title" className="section-title card-header">
              Attempt latency
            </h2>
            <dl className="kv kv-inline">
              <dt>p50</dt>
              <dd className="mono num">{formatLatency(s!.attemptLatencyMs.p50)}</dd>
              <dt>p95</dt>
              <dd className="mono num">{formatLatency(s!.attemptLatencyMs.p95)}</dd>
              <dt>p99</dt>
              <dd className="mono num">{formatLatency(s!.attemptLatencyMs.p99)}</dd>
            </dl>
            <p className="caption muted mt-2">Time from sending the request to the end of the response, as measured by the worker.</p>
          </section>

          <section className="card" aria-labelledby="failing-title">
            <h2 id="failing-title" className="section-title card-header">
              Endpoints with the most failed attempts
            </h2>
            {s!.topFailingEndpoints.length === 0 ? (
              <p className="ui-text muted">No failed attempts in this window.</p>
            ) : (
              <FailingEndpoints rows={s!.topFailingEndpoints} />
            )}
          </section>
        </>
      )}
    </>
  );
}
