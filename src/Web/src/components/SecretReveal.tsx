import { KeyRound } from "lucide-react";
import { CopyButton } from "./CopyButton";

/**
 * Shows a signing secret the one time the API returns it. The service stores it encrypted and never
 * returns it again, so the copy is the user's only chance.
 */
export function SecretReveal({ secret, rotated, onDismiss }: { secret: string; rotated: boolean; onDismiss: () => void }) {
  return (
    <section className="secret-panel stack-sm" aria-labelledby="secret-title" role="region">
      <h2 id="secret-title" className="section-title secret-title">
        <KeyRound size={18} strokeWidth={1.5} aria-hidden="true" /> {rotated ? "New signing secret" : "Signing secret"}: shown once
      </h2>
      <p className="ui-text muted">
        Copy it now and store it with your receiver. RelayGrid signs every delivery with it (Standard Webhooks
        headers <code>webhook-id</code>, <code>webhook-timestamp</code>, <code>webhook-signature</code>). It will not
        be shown again{rotated ? "; the previous secret keeps signing alongside it for 24 hours" : ""}.
      </p>
      <div className="secret-value">
        <code className="mono break" aria-label="Signing secret">
          {secret}
        </code>
        <CopyButton value={secret} label="signing secret" showText />
      </div>
      <div>
        <button type="button" className="btn btn-secondary btn-sm" onClick={onDismiss}>
          I have stored it
        </button>
      </div>
    </section>
  );
}
