import { Link, useParams } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { ApiError } from "../../api/client";
import { getJob } from "../../api/jobs";
import { queryKeys } from "../../api/queryKeys";
import { IdChip } from "../../components/CopyButton";
import { PageHeader } from "../../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../components/States";
import { JobStatePill, OutcomePill } from "../../components/StatusPill";
import { formatDateTime } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

function durationMs(start: string, end: string) {
  const ms = new Date(end).getTime() - new Date(start).getTime();
  return Number.isNaN(ms) ? "-" : `${ms.toLocaleString()} ms`;
}

export function JobDetail() {
  const { id = "" } = useParams();
  const { tenant } = useTenant();
  const query = useQuery({
    queryKey: queryKeys.job(tenant, id),
    queryFn: ({ signal }) => getJob(id, signal),
    refetchInterval: (q) => (q.state.data && (q.state.data.job.state === "queued" || q.state.data.job.state === "running") ? 3000 : false),
  });
  useDocumentTitle("Job");

  if (query.isPending) return <LoadingState label="Loading job" />;
  if (query.isError) {
    const notFound = query.error instanceof ApiError && query.error.status === 404;
    return (
      <>
        <PageHeader title={notFound ? "Job not found" : "Job"} back={{ to: "/app/jobs", label: "Jobs" }} />
        {notFound ? <EmptyState title="No job with this id">It may belong to another dev tenant.</EmptyState> : <ErrorState error={query.error} onRetry={() => void query.refetch()} />}
      </>
    );
  }

  const { job, executions } = query.data;
  return (
    <>
      <PageHeader title={<span className="mono">{job.type}</span>} back={{ to: "/app/jobs", label: "Jobs" }} lede="A job's executions are the worker's view of each delivery attempt, including leases that expired." />

      <section className="card" aria-labelledby="job-summary">
        <div className="card-header">
          <h2 id="job-summary" className="section-title">
            Summary
          </h2>
          <JobStatePill state={job.state} />
        </div>
        <dl className="kv">
          <dt>Job id</dt>
          <dd>
            <IdChip id={job.id} label="job id" />
          </dd>
          <dt>Delivery</dt>
          <dd>
            <Link to={`/app/deliveries/${job.deliveryId}`} className="mono">
              {job.deliveryId}
            </Link>
            {job.replayGeneration > 0 && <span className="caption muted"> · replay {job.replayGeneration}</span>}
          </dd>
          <dt>Attempts</dt>
          <dd className="mono num">
            {job.attemptCount} of {job.maxAttempts} ({job.retryPolicy})
          </dd>
          <dt>Run at</dt>
          <dd className="num">
            <time dateTime={job.runAt}>{formatDateTime(job.runAt)}</time>
          </dd>
          <dt>Lease</dt>
          <dd className="mono caption">
            {job.leaseOwner ? (
              <>
                {job.leaseOwner} until {formatDateTime(job.leaseExpiresAt)}
              </>
            ) : (
              "not held"
            )}{" "}
            · fencing token {job.leaseToken}
          </dd>
          {job.cancelRequested && (
            <>
              <dt>Cancellation</dt>
              <dd>Requested; takes effect before the next attempt.</dd>
            </>
          )}
          {job.lastError && (
            <>
              <dt>Last error</dt>
              <dd>{job.lastError}</dd>
            </>
          )}
          <dt>Created</dt>
          <dd className="num">
            <time dateTime={job.createdAt}>{formatDateTime(job.createdAt)}</time>
          </dd>
          <dt>Finished</dt>
          <dd className="num">{job.completedAt ? <time dateTime={job.completedAt}>{formatDateTime(job.completedAt)}</time> : "-"}</dd>
        </dl>
      </section>

      <section className="stack-sm" aria-labelledby="exec-title">
        <h2 id="exec-title" className="section-title">
          Executions
        </h2>
        {executions.length === 0 ? (
          <EmptyState title="No executions yet">The job has not been claimed by a worker yet.</EmptyState>
        ) : (
          <div className="table-wrap responsive">
            <table className="table responsive">
              <caption className="visually-hidden">Executions of this job</caption>
              <thead>
                <tr>
                  <th scope="col" className="num">
                    #
                  </th>
                  <th scope="col">Outcome</th>
                  <th scope="col" className="num">
                    Status
                  </th>
                  <th scope="col">Worker · token</th>
                  <th scope="col">Started</th>
                  <th scope="col" className="num">
                    Duration
                  </th>
                  <th scope="col">Error</th>
                </tr>
              </thead>
              <tbody>
                {executions.map((e, i) => (
                  <tr key={`${e.attemptNumber}-${e.startedAt}-${i}`}>
                    <td data-label="Attempt" className="num mono">
                      {e.attemptNumber}
                    </td>
                    <td data-label="Outcome">
                      <span className="btn-row">
                        <OutcomePill outcome={e.outcome} />
                        {e.superseded && <span className="badge-sample">Superseded</span>}
                      </span>
                    </td>
                    <td data-label="Status" className="num mono">
                      {e.statusCode ?? "-"}
                    </td>
                    <td data-label="Worker" className="mono caption">
                      {e.workerId} · {e.leaseToken}
                    </td>
                    <td data-label="Started" className="num">
                      <time dateTime={e.startedAt}>{formatDateTime(e.startedAt)}</time>
                    </td>
                    <td data-label="Duration" className="num mono">
                      {durationMs(e.startedAt, e.finishedAt)}
                    </td>
                    <td data-label="Error" className="caption">
                      {e.errorKind ? <span className="mono">{e.errorKind}: </span> : null}
                      {e.errorMessage ?? "-"}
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
