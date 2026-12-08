import { useEffect, useRef, useState, type FormEvent } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, ListChecks, Pencil, Power, RefreshCw, Trash2, X } from "lucide-react";
import { ApiError, errorMessage } from "../../api/client";
import {
  createSubscription,
  deleteEndpoint,
  rotateSecret,
  deleteSubscription,
  getEndpoint,
  listSubscriptions,
  updateEndpoint,
} from "../../api/endpoints";
import { queryKeys } from "../../api/queryKeys";
import type { Endpoint, Subscription, UpdateEndpointRequest } from "../../api/types";
import { IdChip } from "../../components/CopyButton";
import { Field } from "../../components/Field";
import { PageHeader } from "../../components/PageHeader";
import { EmptyState, ErrorState, LoadingState, Notice } from "../../components/States";
import { SecretReveal } from "../../components/SecretReveal";
import { EnabledPill } from "../../components/StatusPill";
import { formatDateTime, formatMs } from "../../lib/format";
import { forgetSecret, peekSecret } from "../../lib/secretHandoff";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";
import { EndpointForm, type EndpointFormValues } from "./EndpointForm";

export function EndpointDetail() {
  const { id = "" } = useParams();
  const { tenant } = useTenant();
  const location = useLocation();
  const justCreated = (location.state as { created?: boolean } | null)?.created === true;

  const query = useQuery({
    queryKey: queryKeys.endpoint(tenant, id),
    queryFn: ({ signal }) => getEndpoint(id, signal),
  });
  useDocumentTitle(query.data ? `Endpoint ${query.data.url}` : "Endpoint");

  if (query.isPending) return <LoadingState label="Loading endpoint" />;
  if (query.isError) {
    const notFound = query.error instanceof ApiError && query.error.status === 404;
    return (
      <>
        <PageHeader title={notFound ? "Endpoint not found" : "Endpoint"} back={{ to: "/app/endpoints", label: "Endpoints" }} />
        {notFound ? (
          <EmptyState title="No endpoint with this id">
            It may have been deleted, or it belongs to another dev tenant. Ids from other tenants always return 404.
          </EmptyState>
        ) : (
          <ErrorState error={query.error} onRetry={() => void query.refetch()} />
        )}
      </>
    );
  }

  return <EndpointView endpoint={query.data} justCreated={justCreated} />;
}

function EndpointView({ endpoint, justCreated }: { endpoint: Endpoint; justCreated: boolean }) {
  const { tenant } = useTenant();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState(false);
  const [saved, setSaved] = useState<string | null>(justCreated ? "Endpoint created. Now subscribe it to event types." : null);
  const [secret, setSecret] = useState<{ value: string; rotated: boolean } | null>(() => {
    const value = peekSecret(endpoint.id);
    return value ? { value, rotated: false } : null;
  });

  useEffect(() => forgetSecret(endpoint.id), [endpoint.id]);

  function onUpdated(updated: Endpoint, message: string) {
    queryClient.setQueryData(queryKeys.endpoint(tenant, updated.id), updated);
    void queryClient.invalidateQueries({ queryKey: queryKeys.endpoints(tenant), refetchType: "none" });
    setSaved(message);
  }

  const toggle = useMutation({
    mutationFn: () => updateEndpoint(endpoint.id, { enabled: !endpoint.enabled }),
    onSuccess: (updated) =>
      onUpdated(updated, updated.enabled ? "Endpoint enabled. New events will create deliveries for it." : "Endpoint disabled. New events skip it."),
  });

  async function saveEdit(values: EndpointFormValues) {
    const patch: UpdateEndpointRequest = {};
    if (values.url.trim() !== endpoint.url) patch.url = values.url.trim();
    if (values.description.trim() !== (endpoint.description ?? "")) patch.description = values.description.trim();
    const timeout = Number(values.timeoutMs);
    if (values.timeoutMs.trim() !== "" && timeout !== endpoint.timeoutMs) patch.timeoutMs = timeout;
    if (values.retryPolicy !== endpoint.retryPolicy) patch.retryPolicy = values.retryPolicy;
    if (Object.keys(patch).length === 0) {
      setEditing(false);
      setSaved("Nothing changed.");
      return;
    }
    const updated = await updateEndpoint(endpoint.id, patch);
    onUpdated(updated, "Changes saved.");
    setEditing(false);
  }

  return (
    <>
      <PageHeader
        title={<span className="mono">{endpoint.url}</span>}
        back={{ to: "/app/endpoints", label: "Endpoints" }}
        lede={endpoint.description ?? undefined}
        actions={
          !editing && (
            <>
              <Link to={`/app/deliveries?endpointId=${endpoint.id}`} className="btn btn-secondary">
                <ListChecks size={16} strokeWidth={1.5} aria-hidden="true" /> Deliveries
              </Link>
              <button type="button" className="btn btn-secondary" onClick={() => toggle.mutate()} disabled={toggle.isPending}>
                <Power size={16} strokeWidth={1.5} aria-hidden="true" />
                {toggle.isPending ? "Saving…" : endpoint.enabled ? "Disable" : "Enable"}
              </button>
              <button
                type="button"
                className="btn btn-secondary"
                onClick={() => {
                  setSaved(null);
                  setEditing(true);
                }}
              >
                <Pencil size={16} strokeWidth={1.5} aria-hidden="true" /> Edit
              </button>
            </>
          )
        }
      />

      <div aria-live="polite">
        {saved && (
          <Notice tone="succeeded" icon={<CheckCircle2 size={16} strokeWidth={1.5} aria-hidden="true" />}>
            {saved}
          </Notice>
        )}
      </div>
      {toggle.isError && (
        <Notice tone="failed" role="alert" title="Could not change the status">
          {errorMessage(toggle.error)}
        </Notice>
      )}

      {secret && <SecretReveal secret={secret.value} rotated={secret.rotated} onDismiss={() => setSecret(null)} />}

      {editing ? (
        <section aria-labelledby="edit-title" className="stack">
          <h2 id="edit-title" className="section-title">
            Edit endpoint
          </h2>
          <EndpointForm
            initial={{
              url: endpoint.url,
              description: endpoint.description ?? "",
              timeoutMs: String(endpoint.timeoutMs),
              retryPolicy: endpoint.retryPolicy,
            }}
            submitLabel="Save changes"
            submittingLabel="Saving…"
            onSubmit={saveEdit}
            onCancel={() => setEditing(false)}
          />
        </section>
      ) : (
        <section className="card" aria-labelledby="details-title">
          <h2 id="details-title" className="section-title card-header">
            Details
          </h2>
          <dl className="kv">
            <dt>Id</dt>
            <dd>
              <IdChip id={endpoint.id} label="endpoint id" />
            </dd>
            <dt>Status</dt>
            <dd>
              <EnabledPill enabled={endpoint.enabled} />
            </dd>
            <dt>URL</dt>
            <dd className="mono">{endpoint.url}</dd>
            <dt>Description</dt>
            <dd>{endpoint.description ?? <span className="muted">None</span>}</dd>
            <dt>Retry policy</dt>
            <dd className="mono">{endpoint.retryPolicy}</dd>
            <dt>Timeout</dt>
            <dd className="mono num">{formatMs(endpoint.timeoutMs)}</dd>
            <dt>Created</dt>
            <dd className="num">
              <time dateTime={endpoint.createdAt}>{formatDateTime(endpoint.createdAt)}</time>
            </dd>
            <dt>Updated</dt>
            <dd className="num">
              <time dateTime={endpoint.updatedAt}>{formatDateTime(endpoint.updatedAt)}</time>
            </dd>
          </dl>
        </section>
      )}

      <Subscriptions endpoint={endpoint} />
      <SigningSecret endpoint={endpoint} onRotated={(value) => setSecret({ value, rotated: true })} />
      <DeleteEndpoint endpoint={endpoint} />
    </>
  );
}

function Subscriptions({ endpoint }: { endpoint: Endpoint }) {
  const { tenant } = useTenant();
  const queryClient = useQueryClient();
  const key = queryKeys.subscriptions(tenant, endpoint.id);
  const query = useQuery({ queryKey: key, queryFn: ({ signal }) => listSubscriptions(endpoint.id, signal) });
  const [eventType, setEventType] = useState("");
  const [fieldError, setFieldError] = useState<string[] | undefined>(undefined);
  const [status, setStatus] = useState("");
  const inputRef = useRef<HTMLInputElement>(null);

  const add = useMutation({
    mutationFn: (type: string) => createSubscription(endpoint.id, type),
    onSuccess: (created) => {
      queryClient.setQueryData<Subscription[]>(key, (old) =>
        [...(old ?? []), created].sort((a, b) => a.eventType.localeCompare(b.eventType)),
      );
      setEventType("");
      setFieldError(undefined);
      setStatus(`Subscribed to ${created.eventType}.`);
      inputRef.current?.focus();
    },
    onError: (error) => {
      if (error instanceof ApiError) {
        const messages = error.fieldErrors.eventType ?? (error.status === 409 ? [error.message] : undefined);
        setFieldError(messages ?? [error.message]);
      } else {
        setFieldError([errorMessage(error)]);
      }
      inputRef.current?.focus();
    },
  });

  const remove = useMutation({
    mutationFn: (sub: Subscription) => deleteSubscription(endpoint.id, sub.id).then(() => sub),
    onSuccess: (sub) => {
      queryClient.setQueryData<Subscription[]>(key, (old) => (old ?? []).filter((s) => s.id !== sub.id));
      setStatus(`Unsubscribed from ${sub.eventType}.`);
      inputRef.current?.focus();
    },
  });

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    setStatus("");
    const value = eventType.trim();
    if (value === "") {
      setFieldError(["Enter an event type such as invoice.paid, or * for every type."]);
      inputRef.current?.focus();
      return;
    }
    add.mutate(value);
  }

  return (
    <section className="card stack" aria-labelledby="subs-title">
      <div>
        <h2 id="subs-title" className="section-title">
          Subscriptions
        </h2>
        <p className="muted ui-text mt-1">
          New events of these types create a delivery for this endpoint{endpoint.enabled ? "" : " once it is enabled"}.
          Use <code>*</code> to receive every type.
        </p>
      </div>

      {query.isPending ? (
        <LoadingState label="Loading subscriptions" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : query.data.length === 0 ? (
        <p className="ui-text muted">No subscriptions yet: this endpoint receives no events.</p>
      ) : (
        <ul className="sub-list" aria-label="Subscribed event types">
          {query.data.map((s) => (
            <li key={s.id} className="tag">
              <span>{s.eventType}</span>
              <button
                type="button"
                className="btn btn-ghost btn-sm btn-icon"
                aria-label={`Remove subscription ${s.eventType}`}
                onClick={() => remove.mutate(s)}
                disabled={remove.isPending}
              >
                <X size={14} strokeWidth={1.5} aria-hidden="true" />
              </button>
            </li>
          ))}
        </ul>
      )}

      {remove.isError && (
        <Notice tone="failed" role="alert">
          {errorMessage(remove.error)}
        </Notice>
      )}

      <form className="inline-form" onSubmit={onSubmit} noValidate>
        <Field label="Event type" errors={fieldError} help="Lowercase words separated by dots, e.g. invoice.paid.">
          <input
            ref={inputRef}
            className="input mono"
            value={eventType}
            onChange={(e) => setEventType(e.target.value)}
            placeholder="invoice.paid"
            autoComplete="off"
            spellCheck={false}
          />
        </Field>
        <button type="submit" className="btn btn-secondary inline-submit" disabled={add.isPending}>
          {add.isPending ? "Adding…" : "Add subscription"}
        </button>
      </form>
      <p className="visually-hidden" role="status" aria-live="polite">
        {status}
      </p>
    </section>
  );
}

function DeleteEndpoint({ endpoint }: { endpoint: Endpoint }) {
  const { tenant } = useTenant();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [confirming, setConfirming] = useState(false);
  const confirmRef = useRef<HTMLButtonElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);

  const del = useMutation({
    mutationFn: () => deleteEndpoint(endpoint.id),
    onSuccess: async () => {
      queryClient.removeQueries({ queryKey: queryKeys.endpoint(tenant, endpoint.id) });
      await queryClient.invalidateQueries({ queryKey: queryKeys.endpoints(tenant) });
      navigate("/app/endpoints", { state: { deleted: endpoint.url } });
    },
  });

  useEffect(() => {
    if (confirming) confirmRef.current?.focus();
  }, [confirming]);

  return (
    <section className="card stack" aria-labelledby="danger-title">
      <div>
        <h2 id="danger-title" className="section-title">
          Delete endpoint
        </h2>
        <p className="muted ui-text mt-1">
          New events stop creating deliveries for it. Existing events and deliveries are kept. This cannot be undone
          from the dashboard.
        </p>
      </div>
      {!confirming ? (
        <div>
          <button ref={triggerRef} type="button" className="btn btn-danger" onClick={() => setConfirming(true)}>
            <Trash2 size={16} strokeWidth={1.5} aria-hidden="true" /> Delete endpoint…
          </button>
        </div>
      ) : (
        <div className="confirm-panel stack-sm" role="group" aria-labelledby="confirm-title">
          <p id="confirm-title" className="ui-text strong">
            Delete <span className="mono break">{endpoint.url}</span>?
          </p>
          {del.isError && (
            <p className="field-error" role="alert">
              {errorMessage(del.error)}
            </p>
          )}
          <div className="btn-row">
            <button
              ref={confirmRef}
              type="button"
              className="btn btn-danger-solid"
              onClick={() => del.mutate()}
              disabled={del.isPending}
            >
              {del.isPending ? "Deleting…" : "Yes, delete"}
            </button>
            <button
              type="button"
              className="btn btn-ghost"
              onClick={() => {
                setConfirming(false);
                window.setTimeout(() => triggerRef.current?.focus(), 0);
              }}
              disabled={del.isPending}
            >
              Cancel
            </button>
          </div>
        </div>
      )}
    </section>
  );
}

function SigningSecret({ endpoint, onRotated }: { endpoint: Endpoint; onRotated: (secret: string) => void }) {
  const [confirming, setConfirming] = useState(false);
  const confirmRef = useRef<HTMLButtonElement>(null);
  const rotate = useMutation({
    mutationFn: () => rotateSecret(endpoint.id),
    onSuccess: (updated) => {
      setConfirming(false);
      if (updated.signingSecret) onRotated(updated.signingSecret);
      window.scrollTo({ top: 0 });
    },
  });

  useEffect(() => {
    if (confirming) confirmRef.current?.focus();
  }, [confirming]);

  return (
    <section className="card stack" aria-labelledby="signing-title">
      <div>
        <h2 id="signing-title" className="section-title">
          Signing secret
        </h2>
        <p className="muted ui-text mt-1">
          Every delivery is signed (Standard Webhooks). The secret is stored encrypted and shown only when it is created
          or rotated. After a rotation the old secret keeps signing for 24 hours, so receivers can switch without
          dropping webhooks.
        </p>
      </div>
      {!confirming ? (
        <div>
          <button type="button" className="btn btn-secondary" onClick={() => setConfirming(true)}>
            <RefreshCw size={16} strokeWidth={1.5} aria-hidden="true" /> Rotate secret…
          </button>
        </div>
      ) : (
        <div className="confirm-panel stack-sm" role="group" aria-label="Confirm secret rotation">
          <p className="ui-text strong">Issue a new signing secret? You will see it once; update your receiver within 24 hours.</p>
          {rotate.isError && (
            <p className="field-error" role="alert">
              {errorMessage(rotate.error)}
            </p>
          )}
          <div className="btn-row">
            <button ref={confirmRef} type="button" className="btn btn-danger-solid" onClick={() => rotate.mutate()} disabled={rotate.isPending}>
              {rotate.isPending ? "Rotating…" : "Yes, rotate"}
            </button>
            <button type="button" className="btn btn-ghost" onClick={() => setConfirming(false)} disabled={rotate.isPending}>
              Cancel
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
