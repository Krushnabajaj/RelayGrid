import { useState } from "react";
import { Link } from "react-router";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { CircleCheck, CircleDashed, CircleX, LoaderCircle, Play } from "lucide-react";
import { errorMessage } from "../../api/client";
import { getDelivery } from "../../api/deliveries";
import { createEndpoint, createSubscription, deleteEndpoint, listEndpoints, updateEndpoint } from "../../api/endpoints";
import { sendEvent } from "../../api/events";
import { createSandbox } from "../../api/gateway";
import { queryKeys } from "../../api/queryKeys";
import { createScenario, getReceivedRequests, type ReceivedRequestsPage } from "../../api/simulator";
import { AttemptTimeline } from "../../components/AttemptTimeline";
import { PageHeader } from "../../components/PageHeader";
import { Notice } from "../../components/States";
import { DeliveryStatePill } from "../../components/StatusPill";
import { useSession, useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";
import { ScenarioVerdict } from "./SimulatorDetail";

type StepState = "todo" | "running" | "done" | "failed";

const STEPS = [
  "Get an API key (a 24-hour sandbox tenant)",
  "Register an endpoint and receive its signing secret (replacing an earlier demo endpoint)",
  "Create a Simulator scenario that fails twice, then recovers, checking signatures with that secret",
  "Point the endpoint at the scenario and subscribe it to invoice.paid",
  "Send an invoice.paid event",
] as const;

/** Marks the endpoints this page creates, so a rerun can remove the previous run's endpoint. */
const DEMO_DESCRIPTION = "Guided demo receiver (Failure Simulator)";

/** Where the Simulator lives when the session doesn't say (a pasted key): the local default. */
const DEFAULT_SIMULATOR = "http://localhost:5103";

interface DemoRun {
  deliveryId: string;
  scenarioId: string;
  endpointId: string;
  eventId: string;
}

/**
 * The guided demo (M6): every step is a real API call through the Gateway, and the result is watched live. The
 * receiver fails twice with 503, RelayGrid retries with backoff, and the third, still-signed attempt succeeds.
 */
export function Demo() {
  useDocumentTitle("Guided demo");
  const { session, signIn } = useSession();
  const [states, setStates] = useState<StepState[]>(STEPS.map(() => "todo"));
  const [error, setError] = useState<string | null>(null);
  const [run, setRun] = useState<DemoRun | null>(null);
  const running = states.includes("running");

  async function start() {
    setError(null);
    setRun(null);
    setStates(STEPS.map(() => "todo"));
    let step = 0;
    const mark = (index: number, state: StepState) => setStates((all) => all.map((s, i) => (i === index ? state : s)));
    try {
      mark(step, "running");
      let current = session;
      if (!current) {
        current = await createSandbox();
        signIn(current);
      }
      mark(step++, "done");

      mark(step, "running");
      // An earlier run's endpoint would also receive this run's event (same tenant, same event type).
      const earlier = (await listEndpoints({ limit: 100 })).data.filter((e) => e.description === DEMO_DESCRIPTION);
      for (const old of earlier) await deleteEndpoint(old.id);
      const simulatorBase = current.allowedDestinationBaseUrl?.replace(/\/$/, "") ?? DEFAULT_SIMULATOR;
      const endpoint = await createEndpoint({
        url: `${simulatorBase}/hooks/pending`,
        description: DEMO_DESCRIPTION,
        retryPolicy: "demo-fast",
      });
      mark(step++, "done");

      mark(step, "running");
      const scenario = await createScenario({
        name: "Demo: fails twice, then recovers",
        mode: "fail_first_n",
        params: { n: 2, status: 503 },
        verifySignature: true,
        signingSecret: endpoint.signingSecret,
      });
      mark(step++, "done");

      mark(step, "running");
      await updateEndpoint(endpoint.id, { url: scenario.hookUrl });
      await createSubscription(endpoint.id, "invoice.paid");
      mark(step++, "done");

      mark(step, "running");
      const sent = await sendEvent(
        { eventType: "invoice.paid", payload: { invoiceId: `inv_demo_${Date.now()}`, amount: 4200, currency: "EUR" } },
        `demo-${crypto.randomUUID()}`,
      );
      const deliveryId = sent.body.deliveries.find((d) => d.endpointId === endpoint.id)?.id;
      if (!deliveryId) throw new Error("The event was accepted but created no delivery.");
      mark(step++, "done");
      setRun({ deliveryId, scenarioId: scenario.id, endpointId: endpoint.id, eventId: sent.body.id });
    } catch (e) {
      mark(step, "failed");
      setError(errorMessage(e));
    }
  }

  return (
    <>
      <PageHeader
        title="Guided demo"
        lede="Watch a webhook fail, retry with backoff, and recover, with every hop real: the Gateway, the Webhook Service, RabbitMQ, the Job Service and the Failure Simulator, all on this machine."
      />

      <section className="card stack" aria-labelledby="steps-title">
        <h2 id="steps-title" className="section-title">
          What happens
        </h2>
        <ol className="demo-steps">
          {STEPS.map((label, i) => (
            <li key={label} data-state={states[i]}>
              <StepIcon state={states[i] ?? "todo"} />
              <span>{label}</span>
            </li>
          ))}
        </ol>
        {!session && <p className="help">No API key yet: the first step creates a sandbox for this browser tab.</p>}
        <div className="btn-row">
          <button type="button" className="btn btn-primary" onClick={() => void start()} disabled={running}>
            <Play size={16} strokeWidth={1.5} aria-hidden="true" /> {run ? "Run it again" : "Run the demo"}
          </button>
        </div>
        <div aria-live="polite">
          {error && (
            <Notice tone="failed" role="alert" title="The demo stopped">
              {error}
            </Notice>
          )}
        </div>
      </section>

      {run && <LiveResult run={run} />}
    </>
  );
}

function StepIcon({ state }: { state: StepState }) {
  const props = { size: 16, strokeWidth: 1.5, "aria-hidden": true } as const;
  const label = { todo: "Not started", running: "In progress", done: "Done", failed: "Failed" }[state];
  return (
    <>
      {state === "done" ? (
        <CircleCheck {...props} />
      ) : state === "failed" ? (
        <CircleX {...props} />
      ) : state === "running" ? (
        <LoaderCircle {...props} className="spin" />
      ) : (
        <CircleDashed {...props} />
      )}
      <span className="visually-hidden">{label}: </span>
    </>
  );
}

function LiveResult({ run }: { run: DemoRun }) {
  const { tenant } = useTenant();
  const queryClient = useQueryClient();
  const delivery = useQuery({
    queryKey: queryKeys.delivery(tenant, run.deliveryId),
    queryFn: ({ signal }) => getDelivery(run.deliveryId, signal),
    // Sandboxes allow 2 requests a second; two reads every 1.5 s stay under it.
    refetchInterval: (query) => (query.state.data && !["pending", "retrying"].includes(query.state.data.delivery.state) ? false : 1_500),
  });
  const finished = delivery.data !== undefined && !["pending", "retrying"].includes(delivery.data.delivery.state);
  // Keep reading the Simulator's report until it covers every attempt the delivery made: the last attempt is
  // recorded by the Simulator before RelayGrid marks the delivery succeeded, but may land between two reads.
  const reportKey = queryKeys.scenarioRequests(tenant, run.scenarioId);
  const reported = queryClient.getQueryData<ReceivedRequestsPage>(reportKey)?.summary.received ?? 0;
  const reportDone = finished && reported >= (delivery.data?.attempts.length ?? 0);
  const report = useQuery({
    queryKey: reportKey,
    queryFn: ({ signal }) => getReceivedRequests(run.scenarioId, signal),
    refetchInterval: reportDone ? false : 1_500,
  });

  return (
    <section className="stack" aria-labelledby="live-title">
      <div className="page-header">
        <h2 id="live-title" className="section-title">
          Live: delivery <span className="mono">{run.deliveryId}</span>
        </h2>
        {delivery.data && <DeliveryStatePill state={delivery.data.delivery.state} />}
      </div>

      {delivery.data?.delivery.state === "succeeded" && (
        <Notice tone="succeeded" role="status" title="Recovered">
          The receiver failed {delivery.data.attempts.filter((a) => a.outcome !== "success").length} times and RelayGrid retried
          until it accepted the webhook. Every attempt carried the same webhook id and a fresh Standard Webhooks signature.
        </Notice>
      )}

      <div className="card">
        {delivery.isError ? (
          <p className="field-error">{errorMessage(delivery.error)}</p>
        ) : delivery.data ? (
          <AttemptTimeline attempts={delivery.data.attempts} state={delivery.data.delivery.state} nextAttemptAt={delivery.data.delivery.nextAttemptAt} />
        ) : (
          <p className="muted ui-text">Waiting for the first attempt…</p>
        )}
      </div>

      {report.data && <ScenarioVerdict summary={report.data.summary} />}

      <p className="ui-text">
        Look closer: <Link to={`/app/deliveries/${run.deliveryId}`}>the delivery</Link> ·{" "}
        <Link to={`/app/simulator/${run.scenarioId}`}>what the Simulator received</Link> · <Link to={`/app/events/${run.eventId}`}>the event</Link> ·{" "}
        <Link to="/app/jobs">the jobs and workers</Link> · <Link to="/app/observability">observability</Link>
      </p>
    </section>
  );
}
