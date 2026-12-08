import { useEffect, useId, useRef, useState } from "react";
import { Link } from "react-router";
import { ChevronDown, KeyRound } from "lucide-react";
import { formatDateTime } from "../lib/format";
import { useSession } from "../lib/TenantContext";

/**
 * Header control showing which API key the dashboard uses (its non-secret prefix), when a sandbox expires, and a way
 * to sign out. A disclosure panel, not a modal: Escape or clicking outside closes it and returns focus to the trigger.
 */
export function SessionMenu() {
  const { session, signOut } = useSession();
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const triggerRef = useRef<HTMLButtonElement>(null);
  const rootRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    function onKey(event: KeyboardEvent) {
      if (event.key === "Escape") {
        setOpen(false);
        triggerRef.current?.focus();
      }
    }
    function onPointer(event: PointerEvent) {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) setOpen(false);
    }
    document.addEventListener("keydown", onKey);
    document.addEventListener("pointerdown", onPointer);
    return () => {
      document.removeEventListener("keydown", onKey);
      document.removeEventListener("pointerdown", onPointer);
    };
  }, [open]);

  if (!session) {
    return (
      <Link to="/app/settings" className="btn btn-secondary btn-sm tenant-trigger">
        <KeyRound size={14} strokeWidth={1.5} aria-hidden="true" />
        <span>Connect</span>
      </Link>
    );
  }

  return (
    <div className="tenant-switcher" ref={rootRef}>
      <button
        ref={triggerRef}
        type="button"
        className="btn btn-secondary btn-sm tenant-trigger"
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((o) => !o)}
        title={`API key ${session.prefix}…`}
      >
        <KeyRound size={14} strokeWidth={1.5} aria-hidden="true" />
        <span className="visually-hidden">API key</span>
        <span className="mono tenant-short">{session.kind === "sandbox" ? "Sandbox" : session.prefix}</span>
        <ChevronDown size={14} strokeWidth={1.5} aria-hidden="true" />
      </button>
      {open && (
        <div id={panelId} className="tenant-panel stack-sm" role="group" aria-label="API key">
          <p className="ui-text strong">{session.kind === "sandbox" ? "Sandbox tenant" : "API key"}</p>
          <p className="help">
            Key <code>{session.prefix}…</code>
            {session.expiresAt && <> · expires {formatDateTime(session.expiresAt)}</>}
          </p>
          {session.kind === "sandbox" && (
            <p className="help">Deliveries may only go to the Failure Simulator. Kept in this tab only.</p>
          )}
          <div className="btn-row">
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => {
                setOpen(false);
                signOut();
              }}
            >
              Sign out
            </button>
          </div>
        </div>
      )}
    </div>
  );
}
