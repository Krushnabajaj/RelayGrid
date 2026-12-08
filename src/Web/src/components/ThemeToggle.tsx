import { useState } from "react";
import { Monitor, Moon, Sun } from "lucide-react";
import { applyThemePreference, getThemePreference, nextThemePreference, type ThemePreference } from "../lib/theme";

const labels: Record<ThemePreference, string> = { system: "System theme", light: "Light theme", dark: "Dark theme" };

/** Cycles system → light → dark. The button's name says the current choice and what a press does. */
export function ThemeToggle() {
  const [preference, setPreference] = useState<ThemePreference>(getThemePreference);
  const next = nextThemePreference(preference);
  const Icon = preference === "light" ? Sun : preference === "dark" ? Moon : Monitor;

  return (
    <button
      type="button"
      className="btn btn-ghost btn-icon"
      aria-label={`${labels[preference]}. Switch to ${labels[next].toLowerCase()}`}
      title={`${labels[preference]} (click for ${labels[next].toLowerCase()})`}
      onClick={() => {
        applyThemePreference(next);
        setPreference(next);
      }}
    >
      <Icon size={18} strokeWidth={1.5} aria-hidden="true" />
    </button>
  );
}
