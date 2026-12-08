// Hand-built system context diagram (ARCHITECTURE.md §3), drawn with HTML so it reflows to a single
// column on phones and reads in order for screen readers. Solid orange outline = running today.

interface Node {
  name: string;
  detail: string;
  built?: boolean;
}

const clients: Node[] = [
  { name: "Developer / client app", detail: "REST /v1 with an API key", built: true },
  { name: "Dashboard (this app)", detail: "Static React client of the same API", built: true },
];

const services: Node[] = [
  { name: "Gateway", detail: "YARP edge, API keys, rate limits (Gatekeeper)", built: true },
  { name: "Webhook Service", detail: "Endpoints, events, deliveries, outbox relay (HookRelay)", built: true },
  { name: "Job Service", detail: "SKIP LOCKED worker, leases, retries (TaskForge)", built: true },
  { name: "Simulator", detail: "Controlled failure receiver (APIForge)", built: true },
];

const infra: Node[] = [
  { name: "PostgreSQL", detail: "One server, a schema and role per service", built: true },
  { name: "RabbitMQ", detail: "delivery.requested, attempt-completed", built: true },
  { name: "Redis", detail: "Rate-limit buckets, key revocation", built: true },
];

function NodeBox({ node }: { node: Node }) {
  return (
    <li className="diagram-node" data-status={node.built ? "built" : "planned"}>
      <strong>{node.name}</strong>
      <span className="caption">{node.detail}</span>
      <span className="visually-hidden">{node.built ? "(running today)" : "(planned)"}</span>
    </li>
  );
}

export function ArchitectureDiagram() {
  return (
    <figure className="diagram card" aria-labelledby="diagram-caption">
      <ul className="diagram-row clients" aria-label="Clients">
        {clients.map((n) => (
          <NodeBox key={n.name} node={n} />
        ))}
      </ul>
      <div className="diagram-arrow" aria-hidden="true">
        ↓ HTTPS /v1 · only the Gateway is public
      </div>
      <ul className="diagram-row services" aria-label="Services">
        {services.map((n) => (
          <NodeBox key={n.name} node={n} />
        ))}
      </ul>
      <div className="diagram-arrow signal" aria-hidden="true">
        ↓ outbox → RabbitMQ → worker → signed POST → endpoint · attempt results flow back
      </div>
      <ul className="diagram-row infra" aria-label="Infrastructure">
        {infra.map((n) => (
          <NodeBox key={n.name} node={n} />
        ))}
      </ul>
      <figcaption id="diagram-caption" className="diagram-legend">
        <span>
          <span className="legend-swatch built" aria-hidden="true" />
          Running locally today
        </span>
        <span>
          <span className="legend-swatch planned" aria-hidden="true" />
          Planned
        </span>
        <span>Event flow: client → Gateway → Webhook Service → outbox → RabbitMQ → Job Service → endpoint.</span>
      </figcaption>
    </figure>
  );
}
