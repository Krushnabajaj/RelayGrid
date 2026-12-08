import { useEffect } from "react";
import { Link, useLocation } from "react-router";
import { Activity, ArrowRight, Cpu, FlaskConical, Info, Layers, ShieldCheck, Webhook, type LucideIcon } from "lucide-react";
import { HeroLogo } from "../components/Logo";
import { Pill, type Tone } from "../components/StatusPill";
import { Notice } from "../components/States";
import { ArchitectureDiagram } from "./ArchitectureDiagram";
import { useDocumentTitle } from "../lib/useDocumentTitle";

interface Capability {
  name: string;
  icon: LucideIcon;
  summary: string;
  points: string[];
  status: { tone: Tone; label: string };
}

// Status mirrors docs/IMPLEMENTATION_STATUS.md. Update both together.
const capabilities: Capability[] = [
  {
    name: "HookRelay",
    icon: Webhook,
    summary: "Webhook endpoints, subscriptions and durable event acceptance.",
    points: [
      "Event, deliveries and outbox rows written in one transaction; 202 only after commit",
      "Idempotency-Key: same request replays the original response, a different body gets 409",
      "Standard Webhooks signatures, retries with backoff and jitter, dead-lettering, replay and cancel",
    ],
    status: { tone: "succeeded", label: "Built" },
  },
  {
    name: "TaskForge",
    icon: Cpu,
    summary: "PostgreSQL-backed jobs that survive worker crashes.",
    points: [
      "FOR UPDATE SKIP LOCKED claiming so many workers never take the same job",
      "Leases with fencing tokens; a recovery sweep requeues expired leases",
      "Event-driven dispatch that lets an idle database sleep; graceful drain on shutdown",
    ],
    status: { tone: "succeeded", label: "Built" },
  },
  {
    name: "Gatekeeper",
    icon: ShieldCheck,
    summary: "The edge: API keys, tenants, rate limits and audit.",
    points: [
      "Hashed API keys with scopes and rotation; signed ES256 identity forwarded to every service",
      "Redis token-bucket rate limits with standard RateLimit headers and an in-process fallback",
      "Sandbox tenants that may only deliver to the simulator; an audit log of key and policy changes",
    ],
    status: { tone: "succeeded", label: "Built" },
  },
  {
    name: "APIForge",
    icon: FlaskConical,
    summary: "A controlled failure simulator to test against.",
    points: [
      "Scenarios: status codes, delays, timeouts, flaky, fail first N then recover",
      "Receiver-side Standard Webhooks verification and an expected-versus-actual report",
      "SSRF guard at connect time: private and metadata addresses are refused",
    ],
    status: { tone: "succeeded", label: "Built" },
  },
  {
    name: "TracePilot",
    icon: Activity,
    summary: "One trace from the API call to every delivery attempt.",
    points: [
      "OpenTelemetry across HTTP, outbox, RabbitMQ and delayed retries",
      "Metrics and structured logs with correlation and tenant ids",
      "Dashboard views computed from RelayGrid's own records; Grafana, Tempo and Loki locally",
    ],
    status: { tone: "succeeded", label: "Built" },
  },
];

const failures: [string, string][] = [
  ["HTTP 500", "Receivers fail or time out, and the event is lost unless someone retries it correctly."],
  ["2×", "Retries deliver the same event twice; receivers need a stable id to deduplicate."],
  ["crash", "A worker dies mid-request; did the receiver get it? Without leases nobody knows."],
  ["backlog", "Queues back up, one tenant floods the system, and nobody can tell afterwards what happened."],
];

const answers: [string, string][] = [
  ["durable", "Accepted means stored: the event is committed before the 202 is sent."],
  ["at-least-once", "Honest delivery semantics, with a stable webhook-id across retries and replays."],
  ["visible", "Every delivery, attempt and status code is a record you can inspect."],
  ["testable", "A failure simulator lets you rehearse outages before your customers do."],
];

const choices: { title: string; body: string }[] = [
  {
    title: "Transactional outbox",
    body: "Event, deliveries and outbox messages commit together, so RabbitMQ being down never loses an accepted event.",
  },
  {
    title: "Idempotency keys, tested under concurrency",
    body: "Eight simultaneous requests with one key produce exactly one event. Reusing a key with a different body is a 409.",
  },
  {
    title: "Schema and role per service",
    body: "Each service connects as its own PostgreSQL role that can only see its own schema, enforced by the database.",
  },
  {
    title: "Keyset pagination",
    body: "Cursors over (created_at, id) stay fast and never skip or repeat rows while new data arrives.",
  },
  {
    title: "Problem Details everywhere",
    body: "Validation errors are RFC 9457 documents with a message per field that names the fix.",
  },
  {
    title: "Tests against real PostgreSQL",
    body: "Integration tests run on Testcontainers with the real bootstrap script and migrations, not an in-memory fake.",
  },
];

export function Landing() {
  useDocumentTitle("");
  const location = useLocation();

  useEffect(() => {
    if (location.hash) {
      document.getElementById(location.hash.slice(1))?.scrollIntoView();
    }
  }, [location.hash]);

  return (
    <>
      <section className="hero" aria-labelledby="hero-title">
        <div className="site-section-inner hero-grid">
          <div>
            <p className="label section-eyebrow">Webhook delivery · job processing · observability</p>
            <h1 id="hero-title">Deliver webhooks reliably, even when the receiver fails.</h1>
            <p className="hero-lede">
              RelayGrid helps developers deliver, test and observe API integrations: durable acceptance, honest
              at-least-once delivery, retries you can see, and a simulator to break things on purpose.
            </p>
            <div className="btn-row hero-actions">
              <Link to="/app/demo" className="btn btn-primary">
                Try the demo <ArrowRight size={16} strokeWidth={1.5} aria-hidden="true" />
              </Link>
              <Link to="/architecture" className="btn btn-secondary">
                Read the architecture
              </Link>
            </div>
            <div className="status-banner">
              <Notice tone="neutral" icon={<Info size={16} strokeWidth={1.5} aria-hidden="true" />}>
                Runs entirely on your machine. The demo creates a 24-hour sandbox, makes a receiver fail twice on purpose,
                and shows RelayGrid retrying until the signed webhook is accepted.
              </Notice>
            </div>
          </div>
          <div className="hero-media">
            <HeroLogo />
          </div>
        </div>
      </section>

      <section className="site-section" aria-labelledby="problem-title">
        <div className="site-section-inner grid-2">
          <div className="stack">
            <p className="label">The problem</p>
            <h2 id="problem-title" className="section-heading">
              Integrations fail in ordinary ways.
            </h2>
            <ul className="problem-list">
              {failures.map(([tag, text]) => (
                <li key={tag}>
                  <span className="mono">{tag}</span>
                  <span>{text}</span>
                </li>
              ))}
            </ul>
          </div>
          <div className="stack">
            <p className="label">The approach</p>
            <h2 className="section-heading">One platform for the whole path.</h2>
            <ul className="problem-list solution-list">
              {answers.map(([tag, text]) => (
                <li key={tag}>
                  <span className="mono">{tag}</span>
                  <span>{text}</span>
                </li>
              ))}
            </ul>
          </div>
        </div>
      </section>

      <section className="site-section" aria-labelledby="capabilities-title">
        <div className="site-section-inner stack-lg">
          <div>
            <p className="label section-eyebrow">Capabilities</p>
            <h2 id="capabilities-title" className="section-heading">
              Five modules, one signal path.
            </h2>
            <p className="section-lede">
              Each module has a clear boundary. The status shown is the real status today, not a promise.
            </p>
          </div>
          <div className="grid-3">
            {capabilities.map(({ name, icon: Icon, summary, points, status }) => (
              <article key={name} className="card feature-card stack-sm">
                <h3>
                  <Icon className="feature-icon" size={20} strokeWidth={1.5} aria-hidden="true" />
                  {name}
                </h3>
                <div>
                  <Pill tone={status.tone}>{status.label}</Pill>
                </div>
                <p>{summary}</p>
                <ul>
                  {points.map((p) => (
                    <li key={p}>{p}</li>
                  ))}
                </ul>
              </article>
            ))}
          </div>
        </div>
      </section>

      <section className="site-section" aria-labelledby="architecture-title">
        <div className="site-section-inner stack-lg">
          <div>
            <p className="label section-eyebrow">Architecture</p>
            <h2 id="architecture-title" className="section-heading">
              Four services, one database server, a broker in between.
            </h2>
            <p className="section-lede">
              Each service owns its schema. Integration events travel through RabbitMQ via a transactional outbox;
              scheduling and recovery live in PostgreSQL. Delivery is at-least-once, never "exactly-once".
            </p>
          </div>
          <ArchitectureDiagram />
          <div>
            <Link to="/architecture" className="btn btn-secondary">
              <Layers size={16} strokeWidth={1.5} aria-hidden="true" /> Full architecture
            </Link>
          </div>
        </div>
      </section>

      <section className="site-section" aria-labelledby="engineering-title">
        <div className="site-section-inner stack-lg">
          <div>
            <p className="label section-eyebrow">Engineering</p>
            <h2 id="engineering-title" className="section-heading">
              Design choices you can check in the code.
            </h2>
            <p className="section-lede">
              No benchmark claims yet: performance runs come in milestone M7 and will be published with their method.
              What exists is listed here and backed by tests in the repository.
            </p>
          </div>
          <div className="grid-3">
            {choices.map((c) => (
              <article key={c.title} className="card feature-card stack-sm">
                <h3>{c.title}</h3>
                <p>{c.body}</p>
              </article>
            ))}
          </div>
        </div>
      </section>

      <section className="site-section" id="getting-started" aria-labelledby="start-title">
        <div className="site-section-inner grid-2">
          <div className="stack">
            <p className="label">Getting started</p>
            <h2 id="start-title" className="section-heading">
              Run it on your machine.
            </h2>
            <p className="muted">
              Prerequisites: Docker Desktop, .NET SDK 10.0.4xx, Node.js 20.16 or newer, and bash (Git Bash on
              Windows). Everything stays local.
            </p>
            <ol className="steps">
              <li>Generate a local .env and start PostgreSQL, RabbitMQ and Redis.</li>
              <li>Apply the Webhook Service migrations, then start the service on port 5101.</li>
              <li>Start the dashboard and open it. It proxies the API, so no CORS setup is needed.</li>
            </ol>
          </div>
          <pre className="terminal" aria-label="Commands">
            <code>
              <span className="comment"># 1. infrastructure</span>
              {"\n"}bash scripts/setup/init-env.sh{"\n"}docker compose up -d{"\n\n"}
              <span className="comment"># 2. Webhook Service</span>
              {"\n"}set -a; . ./.env; set +a{"\n"}dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService -- migrate
              {"\n"}dotnet run --project src/Services/WebhookService/RelayGrid.WebhookService{"\n\n"}
              <span className="comment"># 3. dashboard (http://localhost:5180)</span>
              {"\n"}cd src/Web && npm ci && npm run dev
            </code>
          </pre>
        </div>
      </section>
    </>
  );
}
