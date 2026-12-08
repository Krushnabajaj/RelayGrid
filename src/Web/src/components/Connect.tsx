import { useId, useState, type FormEvent } from "react";
import { useMutation } from "@tanstack/react-query";
import { FlaskConical, KeyRound } from "lucide-react";
import { errorMessage } from "../api/client";
import { createSandbox } from "../api/gateway";
import { sessionFromKey } from "../api/session";
import { useSession } from "../lib/TenantContext";
import { Field } from "./Field";
import { Notice } from "./States";

/**
 * Shown instead of a dashboard page when there is no API key: start a sandbox (one click, 24 hours, deliveries only
 * to the Failure Simulator) or paste a key created with the Gateway's CLI or API.
 */
export function Connect({
  title = "Connect to RelayGrid",
  level = 1,
  onConnected,
}: {
  title?: string;
  /** 2 when embedded under a page heading (Settings). */
  level?: 1 | 2;
  onConnected?: () => void;
}) {
  const { signIn } = useSession();
  const [draft, setDraft] = useState("");
  const [keyError, setKeyError] = useState<string[] | undefined>();
  const headingId = useId();

  const sandbox = useMutation({
    mutationFn: createSandbox,
    onSuccess: (session) => {
      signIn(session);
      onConnected?.();
    },
  });

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    try {
      signIn(sessionFromKey(draft));
      onConnected?.();
    } catch (error) {
      setKeyError([errorMessage(error)]);
    }
  }

  return (
    <section className={`card stack connect${level === 1 ? " connect-page" : ""}`} aria-labelledby={headingId}>
      <div>
        {level === 1 ? (
          <h1 id={headingId} className="page-title">
            {title}
          </h1>
        ) : (
          <h2 id={headingId} className="section-title">
            {title}
          </h2>
        )}
        <p className="muted ui-text mt-1">
          Every request goes through the RelayGrid Gateway with an API key. The key is kept in this browser tab only and
          sent only to this site.
        </p>
      </div>

      <div className="stack-sm">
        <h2 className="section-title">
          <FlaskConical size={16} strokeWidth={1.5} aria-hidden="true" /> Start a sandbox
        </h2>
        <p className="ui-text muted">
          A private tenant for 24 hours with its own API key. It can deliver webhooks only to the built-in Failure
          Simulator, so you can make a receiver fail on purpose and watch RelayGrid retry.
        </p>
        <div className="btn-row">
          <button type="button" className="btn btn-primary" onClick={() => sandbox.mutate()} disabled={sandbox.isPending}>
            {sandbox.isPending ? "Creating sandbox…" : "Start a sandbox"}
          </button>
        </div>
        <div aria-live="polite">
          {sandbox.isError && (
            <Notice tone="failed" role="alert" title="Couldn't create a sandbox">
              {errorMessage(sandbox.error)}
            </Notice>
          )}
        </div>
      </div>

      <form className="stack-sm" onSubmit={onSubmit} noValidate>
        <h2 className="section-title">
          <KeyRound size={16} strokeWidth={1.5} aria-hidden="true" /> Use an API key
        </h2>
        <Field label="API key" errors={keyError} help="Starts with rg_. Create one with POST /v1/api-keys or the Gateway's create-tenant command.">
          <input
            className="input mono"
            type="password"
            value={draft}
            onChange={(e) => {
              setDraft(e.target.value);
              setKeyError(undefined);
            }}
            autoComplete="off"
            spellCheck={false}
          />
        </Field>
        <div className="btn-row">
          <button type="submit" className="btn btn-secondary">
            Use this key
          </button>
        </div>
      </form>
    </section>
  );
}
