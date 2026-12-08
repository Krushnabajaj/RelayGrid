import { isValidElement } from "react";
import { describe, expect, it } from "vitest";
import { highlightJson } from "../components/JsonView";
import { formatBytes, formatMs, formatRelative } from "../lib/format";

// Guards the owner's rule: every colour, font family and radius comes from tokens.css, so switching design
// direction means replacing one file (docs/DESIGN_SYSTEM.md).
const sources = import.meta.glob(["../**/*.{ts,tsx,css}", "!../**/*.test.*", "!./tokens.css"], {
  query: "?raw",
  import: "default",
  eager: true,
}) as Record<string, string>;

const tokens = import.meta.glob("./tokens.css", { query: "?raw", import: "default", eager: true }) as Record<string, string>;

describe("design tokens", () => {
  it("found the source files", () => {
    expect(Object.keys(sources).length).toBeGreaterThan(20);
  });

  it("no component or stylesheet outside tokens.css uses a literal colour", () => {
    const offenders = Object.entries(sources)
      .filter(([, text]) => /#[0-9a-fA-F]{3,8}\b(?![\w-])|\brgba?\(|\bhsla?\(/.test(text.replace(/\/\*[\s\S]*?\*\//g, "")))
      .map(([file]) => file);
    expect(offenders).toEqual([]);
  });

  it("no stylesheet outside tokens.css names a font family or literal radius", () => {
    const css = Object.entries(sources).filter(([file]) => file.endsWith(".css"));
    for (const [file, text] of css) {
      expect(text, file).not.toMatch(/font-family:(?!\s*(?:var\(|inherit))/);
      expect(text, file).not.toMatch(/border-radius:(?!\s*(?:var\(|50%))/); // 50 %: the spinner circle
    }
  });

  it("defines every Switchboard colour token for both themes", () => {
    const text = Object.values(tokens)[0] ?? "";
    const names = [
      "--bg", "--surface", "--surface-2", "--border", "--border-strong", "--text", "--muted", "--primary", "--on-primary",
      "--secondary", "--status-succeeded", "--status-retrying", "--status-failed", "--status-pending", "--status-neutral",
    ];
    for (const name of names) {
      // default (dark) + system light + forced light
      expect(text.match(new RegExp(`${name}:`, "g"))?.length, name).toBe(3);
    }
    expect(text).toContain('prefers-color-scheme: light');
    expect(text).toContain(':root[data-theme="light"]');
    expect(text).toContain("--primary: #ff8f3f;");
    expect(text).toContain("--primary: #b04a0a;");
  });
});

describe("formatting helpers", () => {
  it("formats sizes, durations and relative times", () => {
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(2048)).toBe("2.0 KB");
    expect(formatMs(10000)).toBe("10 s");
    expect(formatMs(1500)).toBe("1500 ms");
    const now = new Date("2026-10-20T12:00:00Z");
    expect(formatRelative("2026-10-20T11:59:50Z", now)).toBe("just now");
    expect(formatRelative("2026-10-20T11:30:00Z", now)).toBe("30 min ago");
  });

  it("highlights JSON keys and values with classes", () => {
    const parts = highlightJson('{\n  "a": "b",\n  "n": 1,\n  "t": true,\n  "z": null\n}');
    const classes = parts
      .filter((p) => isValidElement<{ className: string }>(p))
      .map((p) => (p as { props: { className: string } }).props.className);
    expect(classes).toEqual(["json-key", "json-string", "json-key", "json-number", "json-key", "json-boolean", "json-key", "json-null"]);
  });
});
