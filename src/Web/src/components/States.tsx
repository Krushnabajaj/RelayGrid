import type { ReactNode } from "react";
import { AlertTriangle, Inbox, PlugZap } from "lucide-react";
import { ApiError, errorMessage } from "../api/client";

export function LoadingState({ label = "Loading" }: { label?: string }) {
  return (
    <div className="loading" role="status" aria-live="polite">
      <span className="spinner" aria-hidden="true" />
      <span className="muted ui-text">{label}…</span>
    </div>
  );
}

export function EmptyState({ title, children, action }: { title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="state">
      <h2 className="state-title">
        <Inbox size={16} strokeWidth={1.5} aria-hidden="true" />
        {title}
      </h2>
      {children && <p>{children}</p>}
      {action}
    </div>
  );
}

export function ErrorState({ error, onRetry, title }: { error: unknown; onRetry?: () => void; title?: string }) {
  const unreachable = error instanceof ApiError && error.isUnreachable;
  const Icon = unreachable ? PlugZap : AlertTriangle;
  return (
    <div className="state" role="alert">
      <h2 className="state-title">
        <Icon size={16} strokeWidth={1.5} aria-hidden="true" />
        {title ?? (unreachable ? "Can't reach the Webhook Service" : "Something went wrong")}
      </h2>
      <p>{errorMessage(error)}</p>
      {onRetry && (
        <button type="button" className="btn btn-secondary" onClick={onRetry}>
          Try again
        </button>
      )}
    </div>
  );
}

type NoticeTone = "pending" | "failed" | "retrying" | "succeeded" | "neutral";

export function Notice({
  tone = "pending",
  title,
  children,
  icon,
  role,
}: {
  tone?: NoticeTone;
  title?: string;
  children?: ReactNode;
  icon?: ReactNode;
  role?: "alert" | "status";
}) {
  return (
    <div className="notice" data-tone={tone} role={role}>
      {icon}
      <div className="stack-sm">
        {title && <p className="notice-title">{title}</p>}
        {children && <div>{children}</div>}
      </div>
    </div>
  );
}
