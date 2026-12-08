import type { HealthStatus } from "./types";

/** Reads /health/ready. The default ASP.NET Core writer returns the status as plain text (200 or 503). */
export async function getReadiness(signal?: AbortSignal): Promise<HealthStatus> {
  try {
    const response = await fetch("/health/ready", { signal, headers: { Accept: "text/plain" } });
    const text = (await response.text()).trim();
    if (text === "Healthy" || text === "Degraded" || text === "Unhealthy") return text;
    return "Unreachable";
  } catch (error) {
    if (error instanceof DOMException && error.name === "AbortError") throw error;
    return "Unreachable";
  }
}
