import type { ReactNode } from "react";
import { prettyJson } from "../lib/format";
import { CopyButton } from "./CopyButton";

const TOKEN = /("(?:\\u[\da-fA-F]{4}|\\[^u]|[^\\"])*"(\s*:)?|\b(?:true|false)\b|\bnull\b|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)/g;

/** Splits pretty-printed JSON into spans for light syntax colouring (classes only; colours come from tokens). */
export function highlightJson(text: string): ReactNode[] {
  const parts: ReactNode[] = [];
  let last = 0;
  for (const match of text.matchAll(TOKEN)) {
    const index = match.index ?? 0;
    if (index > last) parts.push(text.slice(last, index));
    const token = match[0];
    let cls = "json-number";
    if (token.startsWith('"')) cls = match[2] ? "json-key" : "json-string";
    else if (token === "true" || token === "false") cls = "json-boolean";
    else if (token === "null") cls = "json-null";
    parts.push(
      <span key={index} className={cls}>
        {token}
      </span>,
    );
    last = index + token.length;
  }
  if (last < text.length) parts.push(text.slice(last));
  return parts;
}

export function JsonView({ value, label = "JSON" }: { value: unknown; label?: string }) {
  const text = prettyJson(value);
  return (
    <figure className="code-block">
      <div className="code-actions">
        <CopyButton value={text} label={label} showText />
      </div>
      <pre tabIndex={0} aria-label={label}>
        <code>{highlightJson(text)}</code>
      </pre>
    </figure>
  );
}
