import { useState, type FormEvent } from "react";
import { ApiError, errorMessage } from "../../api/client";
import { RETRY_POLICIES, type RetryPolicy } from "../../api/types";
import { Field } from "../../components/Field";
import { Notice } from "../../components/States";

export interface EndpointFormValues {
  url: string;
  description: string;
  timeoutMs: string;
  retryPolicy: RetryPolicy;
}

export const emptyEndpointForm: EndpointFormValues = {
  url: "",
  description: "",
  timeoutMs: "10000",
  retryPolicy: "standard",
};

interface EndpointFormProps {
  initial: EndpointFormValues;
  submitLabel: string;
  submittingLabel: string;
  onSubmit: (values: EndpointFormValues) => Promise<unknown>;
  onCancel?: () => void;
}

type Errors = Partial<Record<keyof EndpointFormValues, string[]>>;

/**
 * Create/edit form. Validation is the server's: its Problem Details `errors` are shown next to the
 * matching field, so the rules (https only, no private addresses, …) live in one place.
 */
export function EndpointForm({ initial, submitLabel, submittingLabel, onSubmit, onCancel }: EndpointFormProps) {
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Errors>({});
  const [formError, setFormError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  function set<K extends keyof EndpointFormValues>(key: K, value: EndpointFormValues[K]) {
    setValues((v) => ({ ...v, [key]: value }));
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const local: Errors = {};
    if (values.url.trim() === "") local.url = ["Enter the URL that should receive webhooks."];
    if (values.timeoutMs.trim() !== "" && !/^\d+$/.test(values.timeoutMs.trim())) {
      local.timeoutMs = ["Enter a whole number of milliseconds."];
    }
    setFormError(null);
    if (Object.keys(local).length > 0) {
      setErrors(local);
      focusFirstError(event.currentTarget);
      return;
    }

    setErrors({});
    setSubmitting(true);
    const form = event.currentTarget;
    try {
      await onSubmit(values);
    } catch (error) {
      if (error instanceof ApiError && Object.keys(error.fieldErrors).length > 0) {
        const fieldErrors: Errors = {};
        const unknown: string[] = [];
        for (const [key, messages] of Object.entries(error.fieldErrors)) {
          const field = normaliseKey(key);
          if (field) fieldErrors[field] = messages;
          else unknown.push(...messages);
        }
        setErrors(fieldErrors);
        setFormError(unknown.length > 0 ? unknown.join(" ") : "Fix the highlighted fields and try again.");
        focusFirstError(form);
      } else {
        setFormError(errorMessage(error));
      }
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form className="card stack" onSubmit={handleSubmit} noValidate aria-busy={submitting}>
      {formError && (
        <Notice tone="failed" role="alert" title="The endpoint was not saved">
          {formError}
        </Notice>
      )}
      <Field
        label="URL"
        errors={errors.url}
        help="HTTPS on a public host. Private, loopback and cloud-metadata addresses are rejected."
      >
        <input
          className="input mono"
          type="url"
          inputMode="url"
          value={values.url}
          onChange={(e) => set("url", e.target.value)}
          placeholder="https://api.example.com/webhooks"
          autoComplete="off"
          spellCheck={false}
          required
        />
      </Field>
      <Field label="Description" optional errors={errors.description} help="Up to 500 characters.">
        <input
          className="input"
          value={values.description}
          onChange={(e) => set("description", e.target.value)}
          maxLength={2000}
        />
      </Field>
      <div className="grid-2">
        <Field label="Timeout (ms)" errors={errors.timeoutMs} help="Between 1,000 and 30,000. Default 10,000.">
          <input
            className="input mono"
            inputMode="numeric"
            value={values.timeoutMs}
            onChange={(e) => set("timeoutMs", e.target.value)}
          />
        </Field>
        <Field
          label="Retry policy"
          errors={errors.retryPolicy}
          help="standard: 8 attempts over about 3–4 h. demo-fast: 5 attempts in under 30 s."
        >
          <select className="select" value={values.retryPolicy} onChange={(e) => set("retryPolicy", e.target.value as RetryPolicy)}>
            {RETRY_POLICIES.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
        </Field>
      </div>
      <div className="btn-row">
        <button type="submit" className="btn btn-primary" disabled={submitting}>
          {submitting ? submittingLabel : submitLabel}
        </button>
        {onCancel && (
          <button type="button" className="btn btn-ghost" onClick={onCancel} disabled={submitting}>
            Cancel
          </button>
        )}
      </div>
    </form>
  );
}

function normaliseKey(key: string): keyof EndpointFormValues | null {
  const k = key.replace(/^\$\./, "").toLowerCase();
  if (k === "url") return "url";
  if (k === "description") return "description";
  if (k === "timeoutms") return "timeoutMs";
  if (k === "retrypolicy") return "retryPolicy";
  return null;
}

function focusFirstError(form: HTMLFormElement) {
  // Wait for React to render aria-invalid before focusing.
  window.setTimeout(() => form.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), 0);
}
