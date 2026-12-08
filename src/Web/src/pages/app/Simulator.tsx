import { useState, type FormEvent } from "react";
import { Link } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { FlaskConical } from "lucide-react";
import { ApiError, errorMessage } from "../../api/client";
import { queryKeys } from "../../api/queryKeys";
import { createScenario, listScenarios, SCENARIO_MODES, type Scenario, type ScenarioMode, type ScenarioParams } from "../../api/simulator";
import { CopyButton } from "../../components/CopyButton";
import { Field } from "../../components/Field";
import { PageHeader } from "../../components/PageHeader";
import { EmptyState, ErrorState, LoadingState, Notice } from "../../components/States";
import { formatDateTime } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

export function Simulator() {
  useDocumentTitle("Simulator");
  const { tenant } = useTenant();
  const [created, setCreated] = useState<Scenario | null>(null);
  const query = useQuery({ queryKey: queryKeys.scenarios(tenant), queryFn: ({ signal }) => listScenarios(null, signal), refetchInterval: 10_000 });

  return (
    <>
      <PageHeader
        title="Failure Simulator"
        lede="APIForge: receivers that fail on purpose. Point an endpoint at a scenario's hook URL, send an event, and compare what the scenario expected with what it received."
        actions={
          <Link to="/app/demo" className="btn btn-secondary">
            Guided demo
          </Link>
        }
      />

      {created && (
        <Notice tone="succeeded" role="status" title={`Scenario "${created.name}" created`}>
          <span className="stack-sm">
            <span>
              Hook URL <span className="mono break">{created.hookUrl}</span> <CopyButton value={created.hookUrl} label="hook URL" /> Use it as an
              endpoint's URL.
            </span>
            {created.signingSecret && (
              <span>
                Generated verification secret (shown once): <span className="mono break">{created.signingSecret}</span>{" "}
                <CopyButton value={created.signingSecret} label="verification secret" />
              </span>
            )}
          </span>
        </Notice>
      )}

      <CreateScenario onCreated={setCreated} />

      <section aria-labelledby="scenarios-title" className="stack-sm">
        <h2 id="scenarios-title" className="section-title">
          Scenarios
        </h2>
        {query.isPending ? (
          <LoadingState label="Loading scenarios" />
        ) : query.isError ? (
          <ErrorState error={query.error} onRetry={() => void query.refetch()} title="Can't read the Simulator" />
        ) : query.data.data.length === 0 ? (
          <EmptyState title="No scenarios yet">Create one above. Scenarios expire after 24 hours.</EmptyState>
        ) : (
          <div className="table-wrap responsive">
            <table className="table responsive">
              <caption className="visually-hidden">Scenarios, newest first</caption>
              <thead>
                <tr>
                  <th scope="col">Name</th>
                  <th scope="col">Behaviour</th>
                  <th scope="col" className="num">
                    Received
                  </th>
                  <th scope="col">Signatures</th>
                  <th scope="col">Expires</th>
                </tr>
              </thead>
              <tbody>
                {query.data.data.map((s) => (
                  <tr key={s.id}>
                    <td data-label="Name">
                      <Link to={`/app/simulator/${s.id}`}>{s.name}</Link>
                    </td>
                    <td data-label="Behaviour" className="min-w-0">
                      <span className="break">{s.expected}</span>
                    </td>
                    <td data-label="Received" className="num mono">
                      {s.receivedCount}
                    </td>
                    <td data-label="Signatures">{s.verifySignature ? "Verified" : "Not checked"}</td>
                    <td data-label="Expires" className="num">
                      <time dateTime={s.expiresAt}>{formatDateTime(s.expiresAt)}</time>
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

function CreateScenario({ onCreated }: { onCreated: (scenario: Scenario) => void }) {
  const { tenant } = useTenant();
  const queryClient = useQueryClient();
  const [name, setName] = useState("Fails twice, then recovers");
  const [mode, setMode] = useState<ScenarioMode>("fail_first_n");
  const [n, setN] = useState("2");
  const [status, setStatus] = useState("503");
  const [percent, setPercent] = useState("50");
  const [delayMs, setDelayMs] = useState("3000");
  const [statuses, setStatuses] = useState("500, 503, 200");
  const [verify, setVerify] = useState(true);
  const [secret, setSecret] = useState("");

  const mutation = useMutation({
    mutationFn: createScenario,
    onSuccess: (scenario) => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.scenarios(tenant) });
      onCreated(scenario);
    },
  });

  const fieldErrors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};
  const errorsFor = (key: string) => fieldErrors[key] ?? fieldErrors[`params.${key}`];

  function params(): ScenarioParams {
    switch (mode) {
      case "always_fail":
        return { status: Number(status) };
      case "fail_first_n":
        return { n: Number(n), status: Number(status) };
      case "flaky_percent":
        return { percent: Number(percent), status: Number(status) };
      case "slow":
        return { delayMs: Number(delayMs) };
      case "status_sequence":
        return { statuses: statuses.split(/[\s,]+/).filter(Boolean).map(Number) };
      default:
        return {};
    }
  }

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    mutation.mutate({ name, mode, params: params(), verifySignature: verify, signingSecret: verify && secret.trim() ? secret.trim() : undefined });
  }

  const help = SCENARIO_MODES.find((m) => m.mode === mode)?.help;
  const usesStatus = mode === "always_fail" || mode === "fail_first_n" || mode === "flaky_percent";

  return (
    <section className="card stack" aria-labelledby="new-scenario-title">
      <h2 id="new-scenario-title" className="section-title">
        <FlaskConical size={16} strokeWidth={1.5} aria-hidden="true" /> New scenario
      </h2>
      <form className="stack" onSubmit={onSubmit} noValidate>
        <div className="form-grid">
          <Field label="Name" errors={errorsFor("name")}>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} maxLength={100} />
          </Field>
          <Field label="Behaviour" help={help} errors={errorsFor("mode")}>
            <select className="input" value={mode} onChange={(e) => setMode(e.target.value as ScenarioMode)}>
              {SCENARIO_MODES.map((m) => (
                <option key={m.mode} value={m.mode}>
                  {m.label}
                </option>
              ))}
            </select>
          </Field>
          {mode === "fail_first_n" && (
            <Field label="Failures before success (n)" errors={errorsFor("n")}>
              <input className="input mono" inputMode="numeric" value={n} onChange={(e) => setN(e.target.value)} />
            </Field>
          )}
          {mode === "flaky_percent" && (
            <Field label="Failure probability (%)" errors={errorsFor("percent")}>
              <input className="input mono" inputMode="numeric" value={percent} onChange={(e) => setPercent(e.target.value)} />
            </Field>
          )}
          {usesStatus && (
            <Field label="Failure status" errors={errorsFor("status")} help="400–599. 410 and most 4xx are not retried.">
              <input className="input mono" inputMode="numeric" value={status} onChange={(e) => setStatus(e.target.value)} />
            </Field>
          )}
          {mode === "slow" && (
            <Field label="Delay (ms)" errors={errorsFor("delayMs")}>
              <input className="input mono" inputMode="numeric" value={delayMs} onChange={(e) => setDelayMs(e.target.value)} />
            </Field>
          )}
          {mode === "status_sequence" && (
            <Field label="Statuses, in order" errors={errorsFor("statuses")}>
              <input className="input mono" value={statuses} onChange={(e) => setStatuses(e.target.value)} />
            </Field>
          )}
        </div>
        <label className="checkbox">
          <input type="checkbox" checked={verify} onChange={(e) => setVerify(e.target.checked)} /> Verify Standard Webhooks signatures
        </label>
        {verify && (
          <Field
            label="Signing secret"
            optional
            errors={errorsFor("signingSecret")}
            help="Paste the endpoint's whsec_… secret so the scenario accepts its signatures. Leave empty to generate one (shown once)."
          >
            <input className="input mono" type="password" value={secret} onChange={(e) => setSecret(e.target.value)} autoComplete="off" spellCheck={false} />
          </Field>
        )}
        {mutation.isError && Object.keys(fieldErrors).length === 0 && (
          <Notice tone="failed" role="alert" title="Couldn't create the scenario">
            {errorMessage(mutation.error)}
          </Notice>
        )}
        <div className="btn-row">
          <button type="submit" className="btn btn-primary" disabled={mutation.isPending}>
            {mutation.isPending ? "Creating…" : "Create scenario"}
          </button>
        </div>
      </form>
    </section>
  );
}
