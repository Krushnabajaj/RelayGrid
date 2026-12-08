import { useState } from "react";
import { Connect } from "../../components/Connect";
import { PageHeader } from "../../components/PageHeader";
import { formatDateTime } from "../../lib/format";
import {
  applyThemePreference,
  getThemePreference,
  type ThemePreference,
} from "../../lib/theme";
import { useSession } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

const themes: { value: ThemePreference; label: string; help: string }[] = [
  {
    value: "system",
    label: "System",
    help: "Follow the operating system setting.",
  },
  { value: "dark", label: "Dark", help: "The default Switchboard theme." },
  { value: "light", label: "Light", help: "High-contrast light surfaces." },
];

export function SettingsPage() {
  useDocumentTitle("Settings");
  const { session, signOut } = useSession();
  const [theme, setTheme] = useState<ThemePreference>(getThemePreference);

  return (
    <>
      <PageHeader
        title="Settings"
        lede="Stored in this browser only. Nothing is sent anywhere except this site's RelayGrid Gateway."
      />

      <div className="settings-grid">
        {session ? (
          <section className="card stack" aria-labelledby="key-title">
            <h2 id="key-title" className="section-title">
              API key
            </h2>
            <dl className="kv">
              <dt>Key</dt>
              <dd className="mono">{session.prefix}…</dd>
              <dt>Kind</dt>
              <dd>
                {session.kind === "sandbox"
                  ? "Sandbox tenant (deliveries only to the Failure Simulator)"
                  : "API key"}
              </dd>
              {session.tenantId && (
                <>
                  <dt>Tenant</dt>
                  <dd className="mono">{session.tenantId}</dd>
                </>
              )}
              {session.expiresAt && (
                <>
                  <dt>Expires</dt>
                  <dd>{formatDateTime(session.expiresAt)}</dd>
                </>
              )}
            </dl>
            <p className="help">
              Sent as <code>Authorization: Bearer</code> to the Gateway, which
              checks it, applies the tenant's rate limits and forwards a
              short-lived signed identity to the services. Kept in this tab's
              session storage only.
            </p>
            <div className="btn-row">
              <button
                type="button"
                className="btn btn-secondary"
                onClick={signOut}
              >
                Sign out
              </button>
            </div>
          </section>
        ) : (
          <Connect title="API key" level={2} />
        )}

        <div className="settings-side">
          <section className="card stack" aria-labelledby="theme-title">
            <h2 id="theme-title" className="section-title">
              Theme
            </h2>
            <fieldset className="radio-group">
              <legend className="visually-hidden">Theme</legend>
              {themes.map((t) => (
                <label key={t.value} className="radio-option">
                  <input
                    type="radio"
                    name="theme"
                    value={t.value}
                    checked={theme === t.value}
                    onChange={() => {
                      applyThemePreference(t.value);
                      setTheme(t.value);
                    }}
                  />
                  <span>
                    <span className="strong ui-text">{t.label}</span>
                    <span className="help"> {t.help}</span>
                  </span>
                </label>
              ))}
            </fieldset>
          </section>
        </div>
      </div>
    </>
  );
}
