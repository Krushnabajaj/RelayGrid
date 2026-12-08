import { useEffect, useRef, useState } from "react";
import { Check, Copy } from "lucide-react";

interface CopyButtonProps {
  value: string;
  /** What is being copied, for the accessible name, e.g. "event id". */
  label: string;
  showText?: boolean;
}

/** Copies `value` and announces "Copied" through a polite live region (DESIGN_SYSTEM §5). */
export function CopyButton({ value, label, showText = false }: CopyButtonProps) {
  const [state, setState] = useState<"idle" | "copied" | "failed">("idle");
  const timer = useRef<number | undefined>(undefined);

  useEffect(() => () => window.clearTimeout(timer.current), []);

  async function copy() {
    try {
      await navigator.clipboard.writeText(value);
      setState("copied");
    } catch {
      setState("failed");
    }
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => setState("idle"), 2000);
  }

  const Icon = state === "copied" ? Check : Copy;
  return (
    <>
      <button
        type="button"
        className={`btn btn-ghost btn-sm${showText ? "" : " btn-icon"}`}
        onClick={copy}
        aria-label={showText ? undefined : `Copy ${label}`}
        title={`Copy ${label}`}
      >
        <Icon size={14} strokeWidth={1.5} aria-hidden="true" />
        {showText && <span>{state === "copied" ? "Copied" : "Copy"}</span>}
      </button>
      <span className="visually-hidden" role="status" aria-live="polite">
        {state === "copied" ? `Copied ${label}` : state === "failed" ? `Could not copy ${label}` : ""}
      </span>
    </>
  );
}

/** A monospaced id with a copy button. */
export function IdChip({ id, label = "id" }: { id: string; label?: string }) {
  return (
    <span className="id-chip">
      <span title={id}>{id}</span>
      <CopyButton value={id} label={label} />
    </span>
  );
}
