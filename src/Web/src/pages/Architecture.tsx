import { Link } from "react-router";
import { Info } from "lucide-react";
import { Notice } from "../components/States";
import { DeliveryStatePill } from "../components/StatusPill";
import type { DeliveryState } from "../api/types";
import { ArchitectureDiagram } from "./ArchitectureDiagram";
import { useDocumentTitle } from "../lib/useDocumentTitle";

// A readable summary of docs/ARCHITECTURE.md. The repository document is the source of truth; keep this
// page in step with it when the design changes.

const lifecycle = [
  "The client sends POST /v1/events with an Idempotency-Key. The Gateway checks the API key, its scopes and the tenant's rate limit.",
  "The Webhook Service writes the event, one delivery per matching endpoint and one outbox message per delivery in a single transaction.",
  "Only after that commit does it answer 202 Accepted with the event id and delivery ids. Accepted is not delivered.",
  "The outbox relay publishes delivery.requested to RabbitMQ with publisher confirms, and marks each row only after the confirm.",
  "The Job Service inserts an idempotent job, claims due jobs with FOR UPDATE SKIP LOCKED and a lease, and POSTs the signed payload.",
  "The attempt result travels back as delivery.attempt-completed, and the Webhook Service records the attempt and moves the delivery state.",
];

const states: { state: DeliveryState; meaning: string }[] = [
  { state: "pending", meaning: "Accepted and waiting for its first attempt." },
  { state: "retrying", meaning: "A retryable failure (5xx, 408, 425, 429, timeout); another attempt is scheduled." },
  { state: "succeeded", meaning: "The receiver answered 2xx. Final." },
  { state: "failed", meaning: "Non-retryable: most 4xx, any 3xx (redirects are never followed), or a blocked destination." },
  { state: "dead_lettered", meaning: "Retries ran out. Can be replayed." },
  { state: "cancelled", meaning: "Cancelled by the user before it succeeded. Final." },
];

const idempotency: [string, string][] = [
  ["Client → POST /v1/events", "Idempotency-Key unique per tenant for 24 h. Same body replays the original 202 (Idempotent-Replayed: true); a different body is 409."],
  ["Outbox → RabbitMQ", "At-least-once. A crash between publish and mark re-publishes; it never loses a message."],
  ["RabbitMQ → consumers", "An inbox table written in the handler's transaction skips duplicates."],
  ["RelayGrid → receiver", "At-least-once. webhook-id is stable across retries and replays so receivers can deduplicate."],
];

const tradeoffs: [string, string][] = [
  ["Event + deliveries + outbox", "Strongly consistent: one transaction. Accepted events always have their deliveries."],
  ["Delivery state vs job state", "Eventually consistent via messages, typically milliseconds."],
  ["Retry policy", "Snapshotted when the job is created; edits do not affect in-flight jobs."],
  ["Ordering", "Not guaranteed, not even per endpoint, because retries reorder by design. Payloads carry occurredAt."],
];

export function Architecture() {
  useDocumentTitle("Architecture");
  return (
    <section className="site-section">
      <div className="site-section-inner stack-lg">
        <div>
          <p className="label section-eyebrow">Architecture</p>
          <h1 className="section-heading">How an event becomes a delivery.</h1>
          <p className="section-lede">
            A summary of the design in <code>docs/ARCHITECTURE.md</code>. Four backend deployables, one static
            frontend and three infrastructure dependencies, not seven microservices.
          </p>
        </div>

        <Notice tone="neutral" icon={<Info size={16} strokeWidth={1.5} aria-hidden="true" />} title="Status: proposed design, partly built">
          The Webhook Service (endpoints, subscriptions, durable event acceptance, outbox relay) runs today. The Gateway,
          Job Service and Simulator are being built. Everything runs locally; nothing is deployed.
        </Notice>

        <ArchitectureDiagram />

        <div className="prose">
          <h2>The happy path</h2>
          <ol className="steps">
            {lifecycle.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
          <p>
            <strong>The broker is not on the acceptance path.</strong> If RabbitMQ is down, events are still accepted;
            outbox rows wait and drain when it returns. PostgreSQL, not RabbitMQ, is the system of record for jobs.
          </p>

          <h2>Delivery states</h2>
          <p>
            Invalid transitions are rejected in the domain and guarded in SQL, so two concurrent writers cannot both win.
            The event's status is derived from its deliveries rather than stored.
          </p>
        </div>

        <div className="table-wrap responsive">
          <table className="table responsive">
            <caption className="visually-hidden">Delivery states</caption>
            <thead>
              <tr>
                <th scope="col">State</th>
                <th scope="col">Meaning</th>
              </tr>
            </thead>
            <tbody>
              {states.map(({ state, meaning }) => (
                <tr key={state}>
                  <td data-label="State">
                    <DeliveryStatePill state={state} />
                  </td>
                  <td data-label="Meaning">{meaning}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="prose">
          <h2>Retries</h2>
          <p>
            Exponential backoff with full jitter: <code>delay(n) = random(0, min(cap, base × 2^(n−1)))</code>, with a
            one-second floor. The <code>standard</code> policy makes 8 attempts (base 30 s, cap 1 h); <code>demo-fast</code>{" "}
            makes 5 (base 1 s, cap 10 s). Jitter spreads retries after an outage so they do not arrive as a storm.
          </p>
          <h2>Idempotency at every boundary</h2>
        </div>

        <div className="table-wrap responsive">
          <table className="table responsive">
            <caption className="visually-hidden">Idempotency mechanisms</caption>
            <thead>
              <tr>
                <th scope="col">Boundary</th>
                <th scope="col">Mechanism</th>
              </tr>
            </thead>
            <tbody>
              {idempotency.map(([boundary, mechanism]) => (
                <tr key={boundary}>
                  <td data-label="Boundary" className="mono caption">
                    {boundary}
                  </td>
                  <td data-label="Mechanism">{mechanism}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="prose">
          <h2>Consistency trade-offs</h2>
        </div>
        <div className="table-wrap responsive">
          <table className="table responsive">
            <caption className="visually-hidden">Consistency trade-offs</caption>
            <thead>
              <tr>
                <th scope="col">Where</th>
                <th scope="col">Model and consequence</th>
              </tr>
            </thead>
            <tbody>
              {tradeoffs.map(([where, model]) => (
                <tr key={where}>
                  <td data-label="Where">{where}</td>
                  <td data-label="Model">{model}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="prose">
          <h2>Security boundaries</h2>
          <ul>
            <li>Only the Gateway is public; the services accept only its signed ES256 identity token, minted per request for one service.</li>
            <li>Every tenant-owned row carries a tenant id; foreign ids return 404, never 403, so ids cannot be probed.</li>
            <li>
              Outbound requests are SSRF-guarded: HTTPS only, destination checked after DNS resolution, private and
              metadata ranges blocked, no redirects.
            </li>
          </ul>
          <p>
            <Link to="/app">Open the dashboard</Link> to try the parts that exist today.
          </p>
        </div>
      </div>
    </section>
  );
}
