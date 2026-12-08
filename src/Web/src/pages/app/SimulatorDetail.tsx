import { useState } from "react";
import { useNavigate, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { errorMessage } from "../../api/client";
import { queryKeys } from "../../api/queryKeys";
import { deleteScenario, getReceivedRequests, getScenario, type ScenarioSummary } from "../../api/simulator";
import { CopyButton, IdChip } from "../../components/CopyButton";
import { PageHeader } from "../../components/PageHeader";
import { EmptyState, ErrorState, LoadingState, Notice } from "../../components/States";
import { Pill } from "../../components/StatusPill";
import { formatDateTime } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

export function SimulatorDetail() {
  const { id = "" } = useParams();
  const { tenant } = useTenant();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [confirming, setConfirming] = useState(false);
  const scenario = useQuery({ queryKey: queryKeys.scenario(tenant, id), queryFn: ({ signal }) => getScenario(id, signal) });
  useDocumentTitle(scenario.data?.name ?? "Scenario");

  const remove = useMutation({
    mutationFn: () => deleteScenario(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.scenarios(tenant) });
      void navigate("/app/simulator");
    },
  });

  if (scenario.isPending) return <LoadingState label="Loading scenario" />;
  if (scenario.isError) return <ErrorState error={scenario.error} onRetry={() => void scenario.refetch()} />;
  const s = scenario.data;

  return (
    <>
      <PageHeader
        title={s.name}
        lede={s.expected}
        back={{ to: "/app/simulator", label: "Simulator" }}
        actions={
          confirming ? (
            <>
              <button type="button" className="btn btn-danger" onClick={() => remove.mutate()} disabled={remove.isPending} autoFocus>
                Yes, delete
              </button>
              <button type="button" className="btn btn-secondary" onClick={() => setConfirming(false)}>
                Cancel
              </button>
            </>
          ) : (
            <button type="button" className="btn btn-secondary" onClick={() => setConfirming(true)}>
              Delete scenario
            </button>
          )
        }
      />
      {remove.isError && (
        <Notice tone="failed" role="alert">
          {errorMessage(remove.error)}
        </Notice>
      )}

      <section className="card stack-sm" aria-label="Scenario">
        <dl className="kv">
          <dt>Hook URL</dt>
          <dd>
            <span className="mono break">{s.hookUrl}</span> <CopyButton value={s.hookUrl} label="hook URL" />
          </dd>
          <dt>Behaviour</dt>
          <dd className="mono">{s.mode}</dd>
          <dt>Signatures</dt>
          <dd>{s.verifySignature ? "Verified (Standard Webhooks); bad or stale signatures get 401" : "Not checked"}</dd>
          <dt>Expires</dt>
          <dd>{formatDateTime(s.expiresAt)}</dd>
        </dl>
      </section>

      <ReceivedRequests id={id} />
    </>
  );
}

function ReceivedRequests({ id }: { id: string }) {
  const { tenant } = useTenant();
  const query = useQuery({
    queryKey: queryKeys.scenarioRequests(tenant, id),
    queryFn: ({ signal }) => getReceivedRequests(id, signal),
    refetchInterval: 3_000,
  });

  if (query.isPending) return <LoadingState label="Loading received requests" />;
  if (query.isError) return <ErrorState error={query.error} onRetry={() => void query.refetch()} />;
  return (
    <>
      <ScenarioVerdict summary={query.data.summary} />
      <section aria-labelledby="received-title" className="stack-sm">
        <h2 id="received-title" className="section-title">
          Received requests
        </h2>
        <p className="help">Metadata only: the Simulator never stores request bodies. Refreshes every 3 seconds.</p>
        {query.data.data.length === 0 ? (
          <EmptyState title="Nothing received yet">Point an endpoint at the hook URL and send an event.</EmptyState>
        ) : (
          <div className="table-wrap responsive">
            <table className="table responsive">
              <caption className="visually-hidden">Received requests, newest first</caption>
              <thead>
                <tr>
                  <th scope="col">Received</th>
                  <th scope="col" className="num">
                    #
                  </th>
                  <th scope="col">Webhook id</th>
                  <th scope="col">Signature</th>
                  <th scope="col">Answered</th>
                  <th scope="col">Expected</th>
                </tr>
              </thead>
              <tbody>
                {query.data.data.map((r) => (
                  <tr key={r.id}>
                    <td data-label="Received" className="num">
                      <time dateTime={r.receivedAt}>{formatDateTime(r.receivedAt)}</time>
                    </td>
                    <td data-label="#" className="num mono">
                      {r.sequence ?? "-"}
                    </td>
                    <td data-label="Webhook id">{r.webhookId ? <IdChip id={r.webhookId} label="webhook id" /> : "-"}</td>
                    <td data-label="Signature">
                      <SignaturePill valid={r.signatureValid} />
                    </td>
                    <td data-label="Answered" className="mono">
                      {r.outcome}
                      {r.respondedAfterMs !== null && <span className="muted"> · {r.respondedAfterMs} ms</span>}
                    </td>
                    <td data-label="Expected" className="mono">
                      {r.expectedOutcome ?? "-"}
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

function SignaturePill({ valid }: { valid: boolean | null }) {
  if (valid === null) return <Pill tone="neutral">Not checked</Pill>;
  return valid ? <Pill tone="succeeded">Valid</Pill> : <Pill tone="failed">Rejected</Pill>;
}

function describeAnswers(outcomes: Record<string, number>): string {
  const parts = Object.entries(outcomes).map(([outcome, count]) => `${count} × ${outcome}`);
  return parts.length > 0 ? parts.join(", ") : "None yet";
}

/** The Simulator's own report: what it received and whether that matches what the scenario should have answered. */
export function ScenarioVerdict({ summary }: { summary: ScenarioSummary }) {
  let verdict = <Pill tone="neutral">No fixed expectation</Pill>;
  if (summary.matchesExpected === true) verdict = <Pill tone="succeeded">Matches expectation</Pill>;
  if (summary.matchesExpected === false) verdict = <Pill tone="failed">{`${summary.mismatched ?? 0} mismatched`}</Pill>;
  return (
    <section aria-labelledby="summary-title" className="stack-sm">
      <h2 id="summary-title" className="section-title">
        Expected vs actual
      </h2>
      <div className="kpi-grid">
        <div className="card stat-tile">
          <p className="label">Received</p>
          <p className="stat-value num">{summary.received}</p>
        </div>
        <div className="card stat-tile">
          <p className="label">Rejected signatures</p>
          <p className="stat-value num">{summary.rejectedSignatures}</p>
        </div>
        <div className="card stat-tile">
          <p className="label">Answers</p>
          <p className="ui-text mono">{describeAnswers(summary.actualOutcomes)}</p>
        </div>
        <div className="card stat-tile">
          <p className="label">Verdict</p>
          <div>{verdict}</div>
        </div>
      </div>
      {summary.nextExpectedOutcome && <p className="help">The next request will get: {summary.nextExpectedOutcome}</p>}
    </section>
  );
}
