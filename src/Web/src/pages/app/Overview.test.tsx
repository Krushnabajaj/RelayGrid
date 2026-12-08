import { describe, expect, it } from "vitest";
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Overview } from "./Overview";
import { json, mockFetch, renderAt } from "../../test/utils";

const route = { route: "/app", path: "/app" };

function stats(overrides: Record<string, unknown> = {}) {
  return {
    window: "24h",
    since: "2026-10-19T10:00:00Z",
    generatedAt: "2026-10-20T10:00:00Z",
    eventsAccepted: 6,
    deliveriesByState: { pending: 0, retrying: 1, succeeded: 5, failed: 3, dead_lettered: 2, cancelled: 0 },
    attempts: { total: 23, succeeded: 5, retryable: 15, failed: 3 },
    deliverySuccessRate: 0.5,
    firstAttemptSuccessRate: 0.5,
    attemptLatencyMs: { p50: 2006, p95: 2012.8, p99: 2015.3 },
    series: [{ bucket: "2026-10-20T09:00:00Z", attempts: 23, succeeded: 5, failed: 18, p95Ms: 2012.8 }],
    topFailingEndpoints: [{ endpointId: "ep_1", url: "http://localhost:5199/hook", failedAttempts: 15, lastStatusCode: null }],
    ...overrides,
  };
}

const queue = { generatedAt: "", dueNow: 2, waitingForRetry: 1, running: 1, succeededLast24h: 5, failedLast24h: 3, deadLetteredLast24h: 3, oldestDueWaitSeconds: 4.2 };

function api(statsBody: unknown, opts: { endpoints?: number } = {}) {
  return mockFetch([
    { method: "GET", path: /\/v1\/stats\/overview/, respond: () => json(200, statsBody) },
    { method: "GET", path: /\/v1\/stats\/queue$/, respond: () => json(200, queue) },
    {
      method: "GET",
      path: /\/v1\/endpoints/,
      respond: () => json(200, { data: Array.from({ length: opts.endpoints ?? 1 }, (_, i) => ({ id: `ep_${i}`, enabled: true })), nextCursor: null }),
    },
    {
      method: "GET",
      path: /\/v1\/events/,
      respond: () =>
        json(200, {
          data: [{ id: "evt_1", eventType: "invoice.paid", payloadBytes: 10, occurredAt: "2026-10-20T10:00:00Z", acceptedAt: "2026-10-20T10:00:00Z", isSample: false }],
          nextCursor: null,
        }),
    },
  ]);
}

describe("Overview", () => {
  it("shows the service's real figures, delivery states, queue and failing endpoints", async () => {
    api(stats());
    renderAt(<Overview />, route);

    expect(await screen.findByText("6")).toBeInTheDocument();
    expect(screen.getAllByText("50%")).toHaveLength(2);
    expect(screen.getByText("2,012.8 ms")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Dead-lettered\s*2/ })).toHaveAttribute("href", "/app/deliveries?state=dead_lettered");
    expect(screen.getByRole("link", { name: "http://localhost:5199/hook" })).toHaveAttribute("href", "/app/endpoints/ep_1");
    expect(await screen.findByText("4 s")).toBeInTheDocument(); // oldest due wait from the Job Service
    expect(screen.getByRole("link", { name: "invoice.paid" })).toBeInTheDocument();
    expect(screen.queryByText("Sample data")).not.toBeInTheDocument();
  });

  it("says 'No data' instead of 0 % when nothing finished", async () => {
    api(
      stats({
        eventsAccepted: 0,
        attempts: { total: 0, succeeded: 0, retryable: 0, failed: 0 },
        deliverySuccessRate: null,
        firstAttemptSuccessRate: null,
        attemptLatencyMs: { p50: null, p95: null, p99: null },
        series: [],
        topFailingEndpoints: [],
      }),
    );
    renderAt(<Overview />, route);

    expect(await screen.findAllByText("No data")).toHaveLength(3);
    expect(screen.queryByText("0%")).not.toBeInTheDocument();
    expect(screen.getAllByText(/No delivery finished in this window/)).toHaveLength(2);
  });

  it("requests the chosen window", async () => {
    const { requests } = api(stats());
    const user = userEvent.setup();
    renderAt(<Overview />, route);

    await user.click(await screen.findByRole("radio", { name: "Last 7 days" }));

    await waitFor(() => expect(requests.some((r) => r.url.endsWith("/v1/stats/overview?window=7d"))).toBe(true));
  });

  it("shows an empty state when there are no endpoints", async () => {
    api(stats(), { endpoints: 0 });
    renderAt(<Overview />, route);

    expect(await screen.findByRole("heading", { name: "No endpoints yet" })).toBeInTheDocument();
  });

  it("shows one error when the Webhook Service is unreachable", async () => {
    mockFetch([
      { method: "GET", path: /\/v1\//, respond: () => new Response(null, { status: 500 }) },
    ]);
    renderAt(<Overview />, route);

    expect(await screen.findAllByRole("heading", { name: "Can't reach the Webhook Service" })).toHaveLength(1);
  });

  it("keeps working when only the Job Service is down", async () => {
    mockFetch([
      { method: "GET", path: /\/v1\/stats\/queue$/, respond: () => new Response(null, { status: 500 }) },
      { method: "GET", path: /\/v1\/stats\/overview/, respond: () => json(200, stats()) },
      { method: "GET", path: /\/v1\/(endpoints|events)/, respond: () => json(200, { data: [], nextCursor: null }) },
    ]);
    renderAt(<Overview />, route);

    expect(await screen.findByRole("heading", { name: "Can't reach the Job Service" })).toBeInTheDocument();
    expect(screen.getByText("6")).toBeInTheDocument();
  });
});
