import { useSearchParams } from "react-router";
import { STATS_WINDOWS, type StatsWindow } from "../api/types";

/** The stats window lives in the URL (?window=1h) so a view can be shared and survives reloads. Default 24h. */
export function useStatsWindow(): [StatsWindow, (w: StatsWindow) => void] {
  const [params, setParams] = useSearchParams();
  const raw = params.get("window");
  const window = raw && (STATS_WINDOWS as readonly string[]).includes(raw) ? (raw as StatsWindow) : "24h";
  return [window, (w) => setParams(w === "24h" ? {} : { window: w }, { replace: true })];
}

export const windowLabel: Record<StatsWindow, string> = { "1h": "Last hour", "24h": "Last 24 h", "7d": "Last 7 days" };

export function formatPercent(rate: number | null): string {
  return rate === null ? "No data" : rate.toLocaleString(undefined, { style: "percent", maximumFractionDigits: 1 });
}

export function formatLatency(ms: number | null): string {
  return ms === null ? "No data" : `${ms.toLocaleString(undefined, { maximumFractionDigits: 1 })} ms`;
}
