import { useRef, useState, type FormEvent } from "react";
import { Link } from "react-router";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { RefreshCw, Wand2 } from "lucide-react";
import { ApiError, errorMessage, REPLAYED_HEADER } from "../../api/client";
import { sendEvent, type SendEventResult } from "../../api/events";
import { queryKeys } from "../../api/queryKeys";
import { Field } from "../../components/Field";
import { JsonView } from "../../components/JsonView";
import { PageHeader } from "../../components/PageHeader";
import { Notice } from "../../components/States";
import { Pill } from "../../components/StatusPill";
import { formatDateTime } from "../../lib/format";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

const STARTER_PAYLOAD = `{
  "invoiceId": "inv_123",
  "amountCents": 4200,
  "currency": "EUR"
}`;

type Errors = Partial<Record<"eventType" | "payload" | "idempotencyKey", string[]>>;

interface LogEntry {
  at: string;
  key: string | null;
  outcome:
    | { kind: "accepted"; result: SendEventResult }
    | { kind: "error"; status: number; title: string; detail: string; problem: unknown };
}

/** Parses the payload editor's text: must be a JSON object, as the API requires. */
export function parsePayload(text: string): { ok: true; value: Record<string, unknown> } | { ok: false; message: string } {
  if (text.trim() === "") return { ok: false, message: "Enter a JSON object, for example { \"invoiceId\": \"inv_123\" }." };
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch (error) {
    return { ok: false, message: `This is not valid JSON: ${(error as Error).message}` };
  }
  if (typeof value !== "object" || value === null || Array.isArray(value)) {
    return { ok: false, message: "The payload must be a JSON object ({ … }), not an array or a single value." };
  }
  return { ok: true, value: value as Record<string, unknown> };
}

export function SendEvent() {
  useDocumentTitle("Send test event");
  const { tenant } = useTenant();
  const queryClient = useQueryClient();
  const [eventType, setEventType] = useState("invoice.paid");
  const [payload, setPayload] = useState(STARTER_PAYLOAD);
  const [idempotencyKey, setIdempotencyKey] = useState("");
  const [errors, setErrors] = useState<Errors>({});
  const [log, setLog] = useState<LogEntry[]>([]);
  const formRef = useRef<HTMLFormElement>(null);
  const resultRef = useRef<HTMLDivElement>(null);

  const send = useMutation({
    mutationFn: (input: { eventType: string; payload: Record<string, unknown>; key: string | null }) =>
      sendEvent({ eventType: input.eventType, payload: input.payload }, input.key ?? undefined),
    onSuccess: (result, input) => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.events(tenant) });
      addLog({ at: new Date().toISOString(), key: input.key, outcome: { kind: "accepted", result } });
    },
    onError: (error, input) => {
      if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        const fe = error.fieldErrors;
        const mapped: Errors = {};
        for (const [k, v] of Object.entries(fe)) {
          const key = k.toLowerCase();
          if (key === "eventtype") mapped.eventType = v;
          else if (key === "payload") mapped.payload = v;
          else if (key === "idempotency-key") mapped.idempotencyKey = v;
        }
        setErrors(mapped);
        focusFirstInvalid();
      }
      addLog({
        at: new Date().toISOString(),
        key: input.key,
        outcome: {
          kind: "error",
          status: error instanceof ApiError ? error.status : 0,
          title: error instanceof ApiError ? (error.problem?.title ?? "Request failed") : "Request failed",
          detail: errorMessage(error),
          problem: error instanceof ApiError ? error.problem : null,
        },
      });
    },
  });

  function addLog(entry: LogEntry) {
    setLog((l) => [entry, ...l].slice(0, 5));
    window.setTimeout(() => resultRef.current?.focus(), 0);
  }

  function focusFirstInvalid() {
    window.setTimeout(() => formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), 0);
  }

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    const local: Errors = {};
    if (eventType.trim() === "") local.eventType = ["Enter an event type such as invoice.paid."];
    const parsed = parsePayload(payload);
    if (!parsed.ok) local.payload = [parsed.message];
    setErrors(local);
    if (Object.keys(local).length > 0 || !parsed.ok) {
      focusFirstInvalid();
      return;
    }
    send.mutate({ eventType: eventType.trim(), payload: parsed.value, key: idempotencyKey.trim() || null });
  }

  function formatPayload() {
    const parsed = parsePayload(payload);
    if (parsed.ok) {
      setPayload(JSON.stringify(parsed.value, null, 2));
      setErrors((e) => ({ ...e, payload: undefined }));
    } else {
      setErrors((e) => ({ ...e, payload: [parsed.message] }));
    }
  }

  const latest = log[0];

  return (
    <>
      <PageHeader
        title="Send test event"
        back={{ to: "/app/events", label: "Events" }}
        lede={
          <>
            Sends a real <code>POST /v1/events</code> to the Webhook Service as tenant <code>{tenant}</code>. Reuse an
            idempotency key to see the replayed response, or change the payload under the same key to get a 409.
          </>
        }
      />

      <div className="send-grid">
        <form ref={formRef} className="card stack" onSubmit={onSubmit} noValidate aria-busy={send.isPending}>
          <Field label="Event type" errors={errors.eventType} help="Lowercase words separated by dots, e.g. invoice.paid.">
            <input
              className="input mono"
              value={eventType}
              onChange={(e) => setEventType(e.target.value)}
              autoComplete="off"
              spellCheck={false}
            />
          </Field>
          <Field
            label="Payload (JSON object)"
            errors={errors.payload}
            help="Stored verbatim and delivered as the body. Up to 256 KB."
          >
            <textarea
              className="textarea"
              value={payload}
              onChange={(e) => setPayload(e.target.value)}
              spellCheck={false}
              rows={10}
            />
          </Field>
          <div>
            <button type="button" className="btn btn-ghost btn-sm" onClick={formatPayload}>
              <Wand2 size={14} strokeWidth={1.5} aria-hidden="true" /> Format JSON
            </button>
          </div>
          <Field
            label="Idempotency key"
            optional
            errors={errors.idempotencyKey}
            help="Sent as the Idempotency-Key header. Same key and same body replays the first response for 24 h."
          >
            <input
              className="input mono"
              value={idempotencyKey}
              onChange={(e) => setIdempotencyKey(e.target.value)}
              autoComplete="off"
              spellCheck={false}
            />
          </Field>
          <div>
            <button type="button" className="btn btn-ghost btn-sm" onClick={() => setIdempotencyKey(crypto.randomUUID())}>
              <RefreshCw size={14} strokeWidth={1.5} aria-hidden="true" /> Generate key
            </button>
          </div>
          <div className="btn-row">
            <button type="submit" className="btn btn-primary" disabled={send.isPending}>
              {send.isPending ? "Sending…" : "Send event"}
            </button>
          </div>
        </form>

        <section className="stack" aria-labelledby="response-title">
          <h2 id="response-title" className="section-title">
            Response
          </h2>
          <div ref={resultRef} tabIndex={-1} className="stack" aria-live="polite">
            {!latest ? (
              <div className="state">
                <p>Nothing sent yet. The service's answer appears here: status, replay header and body.</p>
              </div>
            ) : latest.outcome.kind === "accepted" ? (
              <AcceptedResult result={latest.outcome.result} keyUsed={latest.key} />
            ) : (
              <ErrorResult outcome={latest.outcome} keyUsed={latest.key} />
            )}
          </div>

          {log.length > 1 && (
            <div className="card">
              <h3 className="label">This session</h3>
              <ol className="send-log">
                {log.map((entry, i) => (
                  <li key={`${entry.at}-${i}`}>
                    <span className="mono caption num">{formatDateTime(entry.at)}</span>
                    {entry.outcome.kind === "accepted" ? (
                      <Pill tone="succeeded">{entry.outcome.result.replayed ? "202 replayed" : "202 accepted"}</Pill>
                    ) : (
                      <Pill tone="failed">{entry.outcome.status === 0 ? "No response" : `${entry.outcome.status}`}</Pill>
                    )}
                    <span className="mono caption truncate">{entry.key ? `key ${entry.key}` : "no key"}</span>
                  </li>
                ))}
              </ol>
            </div>
          )}
        </section>
      </div>
    </>
  );
}

function AcceptedResult({ result, keyUsed }: { result: SendEventResult; keyUsed: string | null }) {
  const n = result.body.deliveries.length;
  return (
    <>
      <Notice tone="succeeded" title={`${result.status} Accepted${result.replayed ? " (replayed)" : ""}`}>
        {result.replayed ? (
          <>
            <code>
              {REPLAYED_HEADER}: true
            </code>
            . The key <code>{keyUsed}</code> was already used with this exact request, so the service returned the
            original response and created nothing new.
          </>
        ) : (
          <>
            Stored with {n === 0 ? "no deliveries (no enabled endpoint is subscribed to this type)" : `${n} ${n === 1 ? "delivery" : "deliveries"}`}.
            Accepted means stored, not delivered.
          </>
        )}
      </Notice>
      <dl className="kv card">
        <dt>Status</dt>
        <dd className="mono">{result.status}</dd>
        <dt>{REPLAYED_HEADER}</dt>
        <dd className="mono">{result.replayed ? "true" : "(not sent)"}</dd>
        <dt>Location</dt>
        <dd className="mono break">{result.location ?? "-"}</dd>
        <dt>Event</dt>
        <dd>
          <Link to={`/app/events/${result.body.id}`} className="mono break">
            {result.body.id}
          </Link>
        </dd>
      </dl>
      <JsonView value={result.body} label="response body" />
    </>
  );
}

function ErrorResult({
  outcome,
  keyUsed,
}: {
  outcome: { status: number; title: string; detail: string; problem: unknown };
  keyUsed: string | null;
}) {
  const conflict = outcome.status === 409;
  return (
    <>
      <Notice tone={conflict ? "retrying" : "failed"} role="alert" title={outcome.status === 0 ? "No response" : `${outcome.status} ${outcome.title}`}>
        {outcome.detail}
        {conflict && keyUsed && (
          <>
            {" "}
            Key: <code>{keyUsed}</code>. Generate a new key to send this as a new event.
          </>
        )}
      </Notice>
      {outcome.problem != null && <JsonView value={outcome.problem} label="problem details" />}
    </>
  );
}
