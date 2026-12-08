import { useEffect, useId, useState } from "react";
import { Link, useSearchParams } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { listJobs, listWorkers } from "../../api/jobs";
import { queryKeys } from "../../api/queryKeys";
import { getQueueStats } from "../../api/stats";
import { JOB_STATES, type JobState } from "../../api/types";
import { PageHeader } from "../../components/PageHeader";
import { Pager } from "../../components/Pager";
import { EmptyState, ErrorState, LoadingState } from "../../components/States";
import { JobStatePill, Pill } from "../../components/StatusPill";
import { formatDateTime, formatRelative } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

const JOBS_PAGE_SIZE = 25;

export function formatWait(seconds: number | null): string {
  if (seconds === null) return "-";
  if (seconds < 60) return `${Math.round(seconds)} s`;
  if (seconds < 3600) return `${Math.round(seconds / 60)} min`;
  return `${(seconds / 3600).toFixed(1)} h`;
}

export function Jobs() {
  useDocumentTitle("Jobs");
  return (
    <>
      <PageHeader
        title="Jobs"
        lede="TaskForge, the Job Service: one webhook.deliver job per delivery (and per replay), claimed by workers with FOR UPDATE SKIP LOCKED under a lease."
      />
      <QueueBacklog />
      <Workers />
      <JobList />
    </>
  );
}

function QueueBacklog() {
  const { tenant } = useTenant();
  const query = useQuery({ queryKey: queryKeys.queue(tenant), queryFn: ({ signal }) => getQueueStats(signal), refetchInterval: 10_000 });
  return (
    <section aria-labelledby="queue-title" className="stack-sm">
      <h2 id="queue-title" className="section-title">
        Queue
      </h2>
      {query.isPending ? (
        <LoadingState label="Loading queue" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} title="Can't read the Job Service queue" />
      ) : (
        <div className="stack-sm">
          <h3 className="label">Now</h3>
          <div className="kpi-grid cols-4">
            <Tile label="Due now" value={query.data.dueNow} />
            <Tile label="Waiting for retry" value={query.data.waitingForRetry} />
            <Tile label="Running" value={query.data.running} />
            <Tile label="Oldest due wait" value={formatWait(query.data.oldestDueWaitSeconds)} />
          </div>
          <h3 className="label mt-2">Last 24 hours</h3>
          <div className="kpi-grid cols-3">
            <Tile label="Succeeded" value={query.data.succeededLast24h} />
            <Tile label="Failed" value={query.data.failedLast24h} />
            <Tile label="Dead-lettered" value={query.data.deadLetteredLast24h} />
          </div>
        </div>
      )}
    </section>
  );
}

function Tile({ label, value }: { label: string; value: number | string }) {
  return (
    <div className="card stat-tile">
      <p className="label">{label}</p>
      <p className="stat-value num">{typeof value === "number" ? value.toLocaleString() : value}</p>
    </div>
  );
}

function Workers() {
  const query = useQuery({ queryKey: queryKeys.workers, queryFn: ({ signal }) => listWorkers(signal), refetchInterval: 15_000 });
  return (
    <section aria-labelledby="workers-title" className="stack-sm">
      <h2 id="workers-title" className="section-title">
        Workers <span className="caption muted">(heartbeat in the last 24 h · shared by all tenants)</span>
      </h2>
      {query.isPending ? (
        <LoadingState label="Loading workers" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} title="Can't read workers" />
      ) : query.data.length === 0 ? (
        <EmptyState title="No workers">No worker has sent a heartbeat in the last 24 hours. Start the Job Service.</EmptyState>
      ) : (
        <div className="table-wrap responsive">
          <table className="table responsive">
            <caption className="visually-hidden">Workers</caption>
            <thead>
              <tr>
                <th scope="col">Worker</th>
                <th scope="col">Health</th>
                <th scope="col" className="num">
                  Active jobs
                </th>
                <th scope="col">Last heartbeat</th>
                <th scope="col">Started</th>
                <th scope="col">Version</th>
              </tr>
            </thead>
            <tbody>
              {query.data.map((w) => (
                <tr key={w.id}>
                  <td data-label="Worker" className="mono caption">
                    {w.id}
                  </td>
                  <td data-label="Health">
                    <Pill tone={w.healthy ? "succeeded" : "neutral"}>{w.healthy ? "Healthy" : w.state === "running" ? "No heartbeat" : w.state}</Pill>
                  </td>
                  <td data-label="Active jobs" className="num mono">
                    {w.activeJobs}
                  </td>
                  <td data-label="Last heartbeat" className="num">
                    <time dateTime={w.lastHeartbeatAt} title={formatDateTime(w.lastHeartbeatAt)}>
                      {formatRelative(w.lastHeartbeatAt)}
                    </time>
                  </td>
                  <td data-label="Started" className="num">
                    <time dateTime={w.startedAt}>{formatDateTime(w.startedAt)}</time>
                  </td>
                  <td data-label="Version" className="mono caption">
                    {w.version}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function JobList() {
  const { tenant } = useTenant();
  const [params, setParams] = useSearchParams();
  const raw = params.get("state");
  const state = raw && (JOB_STATES as readonly string[]).includes(raw) ? (raw as JobState) : null;
  const [stack, setStack] = useState<(string | null)[]>([null]);
  const before = stack[stack.length - 1] ?? null;
  const selectId = useId();

  useEffect(() => setStack([null]), [state]);

  const query = useQuery({
    queryKey: queryKeys.jobPage(tenant, state, before),
    queryFn: ({ signal }) => listJobs({ state, before, limit: JOBS_PAGE_SIZE }, signal),
    placeholderData: keepPreviousData,
  });

  return (
    <section aria-labelledby="jobs-title" className="stack-sm">
      <div className="card-header flush">
        <h2 id="jobs-title" className="section-title">
          Jobs
        </h2>
        <div className="field field-inline">
          <label htmlFor={selectId}>State</label>
          <select
            id={selectId}
            className="select"
            value={state ?? ""}
            onChange={(e) => setParams(e.target.value ? { state: e.target.value } : {})}
          >
            <option value="">All states</option>
            {JOB_STATES.map((s) => (
              <option key={s} value={s}>
                {s.replace("_", "-")}
              </option>
            ))}
          </select>
        </div>
      </div>
      {query.isPending ? (
        <LoadingState label="Loading jobs" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} title="Can't read jobs" />
      ) : query.data.data.length === 0 && stack.length === 1 ? (
        <EmptyState title={state ? `No ${state.replace("_", "-")} jobs` : "No jobs yet"}>
          Jobs are created when the Job Service receives a delivery request from the Webhook Service.
        </EmptyState>
      ) : (
        <div>
          <div className="table-wrap responsive" aria-busy={query.isFetching}>
            <table className="table responsive">
              <caption className="visually-hidden">Jobs, newest first</caption>
              <thead>
                <tr>
                  <th scope="col">Job</th>
                  <th scope="col">State</th>
                  <th scope="col" className="num">
                    Attempts
                  </th>
                  <th scope="col">Delivery</th>
                  <th scope="col">Run at</th>
                  <th scope="col">Lease</th>
                </tr>
              </thead>
              <tbody>
                {query.data.data.map((j) => (
                  <tr key={j.id}>
                    <td data-label="Job" className="min-w-0">
                      <Link to={`/app/jobs/${j.id}`} className="mono caption">
                        {j.id}
                      </Link>
                    </td>
                    <td data-label="State">
                      <JobStatePill state={j.state} />
                    </td>
                    <td data-label="Attempts" className="num mono">
                      {j.attemptCount}/{j.maxAttempts}
                    </td>
                    <td data-label="Delivery" className="min-w-0">
                      <Link to={`/app/deliveries/${j.deliveryId}`} className="mono caption">
                        {j.deliveryId}
                      </Link>
                    </td>
                    <td data-label="Run at" className="num">
                      <time dateTime={j.runAt}>{formatDateTime(j.runAt)}</time>
                    </td>
                    <td data-label="Lease" className="mono caption">
                      {j.leaseOwner ? `${j.leaseOwner} · token ${j.leaseToken}` : `token ${j.leaseToken}`}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            pageNumber={stack.length}
            hasNewer={stack.length > 1}
            nextCursor={query.data.nextCursor}
            onNewer={() => setStack((s) => (s.length > 1 ? s.slice(0, -1) : s))}
            onOlder={(next) => setStack((s) => [...s, next])}
            busy={query.isFetching}
          />
        </div>
      )}
    </section>
  );
}
