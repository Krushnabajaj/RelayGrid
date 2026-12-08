import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Jobs, formatWait } from "./Jobs";
import { JobDetail } from "./JobDetail";
import { Observability } from "./Observability";
import { EndpointDetail } from "./EndpointDetail";
import { fillBuckets, niceMax } from "../../components/AttemptsChart";
import { json, mockFetch, renderAt, sampleEndpoint } from "../../test/utils";
import { App } from "../../App";

const job = {
  id: "job_1",
  deliveryId: "dlv_1",
  replayGeneration: 0,
  type: "webhook.deliver",
  state: "running",
  retryPolicy: "demo-fast",
  attemptCount: 2,
  maxAttempts: 5,
  runAt: "2026-10-20T10:00:00Z",
  leaseOwner: "worker-a",
  leaseExpiresAt: "2026-10-20T10:00:30Z",
  leaseToken: 3,
  cancelRequested: false,
  lastError: null,
  createdAt: "2026-10-20T10:00:00Z",
  updatedAt: "2026-10-20T10:00:00Z",
  completedAt: null,
};

describe("Jobs", () => {
  it("shows the queue, worker health and jobs from the Job Service", async () => {
    const { requests } = mockFetch([
      {
        method: "GET",
        path: /\/v1\/stats\/queue$/,
        respond: () => json(200, { generatedAt: "", dueNow: 3, waitingForRetry: 2, running: 1, succeededLast24h: 40, failedLast24h: 1, deadLetteredLast24h: 0, oldestDueWaitSeconds: 95 }),
      },
      {
        method: "GET",
        path: /\/v1\/workers$/,
        respond: () =>
          json(200, [
            { id: "worker-a", host: "h", version: "1.0.0", startedAt: "2026-10-20T09:00:00Z", lastHeartbeatAt: new Date().toISOString(), activeJobs: 1, state: "running", healthy: true },
            { id: "worker-b", host: "h", version: "1.0.0", startedAt: "2026-10-20T08:00:00Z", lastHeartbeatAt: "2026-10-20T08:30:00Z", activeJobs: 0, state: "running", healthy: false },
          ]),
      },
      { method: "GET", path: /\/v1\/jobs/, respond: () => json(200, { data: [job], nextCursor: "job_1" }) },
    ]);
    const user = userEvent.setup();
    renderAt(<Jobs />, { route: "/app/jobs", path: "/app/jobs" });

    expect(await screen.findByText("2 min")).toBeInTheDocument();
    expect(screen.getByText("40")).toBeInTheDocument();
    const workers = await screen.findByRole("table", { name: "Workers" });
    expect(within(workers).getByText("Healthy")).toBeInTheDocument();
    expect(within(workers).getByText("No heartbeat")).toBeInTheDocument();
    expect(await screen.findByRole("link", { name: "job_1" })).toHaveAttribute("href", "/app/jobs/job_1");
    expect(screen.getByText("2/5")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Older/ }));
    await waitFor(() => expect(requests.at(-1)?.url).toContain("before=job_1"));

    await user.selectOptions(screen.getByLabelText("State"), "failed");
    await waitFor(() => expect(requests.at(-1)?.url).toMatch(/state=failed(?!.*before)/));
  });

  it("formats queue wait times", () => {
    expect(formatWait(null)).toBe("—");
    expect(formatWait(12.4)).toBe("12 s");
    expect(formatWait(600)).toBe("10 min");
    expect(formatWait(5400)).toBe("1.5 h");
  });
});

describe("JobDetail", () => {
  it("shows lease, fencing token and executions including superseded ones", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/jobs\/job_1$/,
        respond: () =>
          json(200, {
            job: { ...job, state: "succeeded", leaseOwner: null, completedAt: "2026-10-20T10:01:00Z" },
            executions: [
              { attemptNumber: 1, workerId: "worker-b", leaseToken: 1, outcome: "unknown", statusCode: null, errorKind: "lease_expired", errorMessage: "Lease expired", startedAt: "2026-10-20T10:00:00Z", finishedAt: "2026-10-20T10:00:30Z", superseded: true },
              { attemptNumber: 2, workerId: "worker-a", leaseToken: 2, outcome: "success", statusCode: 200, errorKind: null, errorMessage: null, startedAt: "2026-10-20T10:00:40Z", finishedAt: "2026-10-20T10:00:40.250Z", superseded: false },
            ],
          }),
      },
    ]);
    renderAt(<JobDetail />, { route: "/app/jobs/job_1", path: "/app/jobs/:id" });

    expect(await screen.findByText(/fencing token 3/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "dlv_1" })).toHaveAttribute("href", "/app/deliveries/dlv_1");
    const table = screen.getByRole("table", { name: "Executions of this job" });
    expect(within(table).getByText("Superseded")).toBeInTheDocument();
    expect(within(table).getByText("250 ms")).toBeInTheDocument();
    expect(within(table).getByText(/lease_expired/)).toBeInTheDocument();
  });
});

describe("Observability", () => {
  it("charts real attempts with a legend, accessible columns and a table view", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/stats\/overview\?window=1h$/,
        respond: () =>
          json(200, {
            window: "1h",
            since: "2026-10-20T09:00:00Z",
            generatedAt: "2026-10-20T10:00:00Z",
            eventsAccepted: 4,
            deliveriesByState: {},
            attempts: { total: 7, succeeded: 4, retryable: 2, failed: 1 },
            deliverySuccessRate: 0.8,
            firstAttemptSuccessRate: 0.6,
            attemptLatencyMs: { p50: 12, p95: 80.5, p99: 99 },
            series: [
              { bucket: "2026-10-20T09:05:00Z", attempts: 1, succeeded: 1, failed: 0, p95Ms: 12 },
              { bucket: "2026-10-20T09:50:00Z", attempts: 6, succeeded: 3, failed: 3, p95Ms: 80.5 },
            ],
            topFailingEndpoints: [],
          }),
      },
    ]);
    renderAt(<Observability />, { route: "/app/observability?window=1h", path: "/app/observability" });

    expect(await screen.findByText("80%")).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: "Last hour" })).toBeChecked();
    const columns = screen.getAllByRole("img");
    expect(columns).toHaveLength(12); // twelve 5-minute buckets, empty ones included
    expect(columns.filter((c) => /1 attempt,/.test(c.getAttribute("aria-label") ?? ""))).toHaveLength(1);
    // Legend entry plus table column header for each series.
    expect(screen.getAllByText("Succeeded")).toHaveLength(2);
    expect(screen.getAllByText("Not succeeded")).toHaveLength(2);
    expect(screen.getByRole("table", { name: "Attempts per bucket" })).toBeInTheDocument();
    expect(screen.getByText("No failed attempts in this window.")).toBeInTheDocument();
  });

  it("shows an empty state when there were no attempts", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/stats\/overview/,
        respond: () =>
          json(200, {
            window: "24h",
            since: "",
            generatedAt: "",
            eventsAccepted: 0,
            deliveriesByState: {},
            attempts: { total: 0, succeeded: 0, retryable: 0, failed: 0 },
            deliverySuccessRate: null,
            firstAttemptSuccessRate: null,
            attemptLatencyMs: { p50: null, p95: null, p99: null },
            series: [],
            topFailingEndpoints: [],
          }),
      },
    ]);
    renderAt(<Observability />, { route: "/app/observability", path: "/app/observability" });
    expect(await screen.findByRole("heading", { name: /No delivery attempts/ })).toBeInTheDocument();
  });

  it("fills empty buckets and picks whole-number axis maxima", () => {
    const buckets = fillBuckets([{ bucket: "2026-10-20T09:10:00Z", attempts: 2, succeeded: 2, failed: 0, p95Ms: 5 }], "1h", "2026-10-20T09:00:00Z", "2026-10-20T10:00:00Z");
    expect(buckets).toHaveLength(12);
    expect(buckets[2]?.attempts).toBe(2);
    expect(buckets.filter((b) => b.attempts === 0)).toHaveLength(11);
    expect(niceMax(0)).toBe(2);
    expect(niceMax(7)).toBe(8);
    expect(niceMax(23)).toBe(30);
    expect(niceMax(140)).toBe(200);
  });
});

describe("Signing secret", () => {
  it("is shown once after creating an endpoint, then never again", async () => {
    mockFetch([
      { method: "POST", path: /\/v1\/endpoints$/, respond: () => json(201, { ...sampleEndpoint, signingSecret: "whsec_test_only" }) },
      { method: "GET", path: /\/subscriptions$/, respond: () => json(200, []) },
      { method: "GET", path: /\/v1\/endpoints\/ep_/, respond: () => json(200, sampleEndpoint) },
      { method: "GET", path: /\/v1\/endpoints/, respond: () => json(200, { data: [sampleEndpoint], nextCursor: null }) },
      { method: "GET", path: /\/health\/ready$/, respond: () => new Response("Healthy") },
    ]);
    const user = userEvent.setup();
    const { unmount } = renderAt(<App />, { route: "/app/endpoints/new", path: "*" });

    await user.type(screen.getByLabelText("URL"), "https://api.example.com/hooks");
    await user.click(screen.getByRole("button", { name: "Create endpoint" }));

    expect(await screen.findByText("whsec_test_only")).toBeInTheDocument();
    expect(screen.getByText(/shown once/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "I have stored it" }));
    expect(screen.queryByText("whsec_test_only")).not.toBeInTheDocument();
    unmount();

    // Opening the same endpoint again (new page load) must not reveal it.
    renderAt(<EndpointDetail />, { route: `/app/endpoints/${sampleEndpoint.id}`, path: "/app/endpoints/:id" });
    expect(await screen.findByRole("heading", { name: "Details" })).toBeInTheDocument();
    expect(screen.queryByText("whsec_test_only")).not.toBeInTheDocument();
  });

  it("rotates after confirmation and shows the new secret once", async () => {
    const { requests } = mockFetch([
      { method: "POST", path: /secret:rotate$/, respond: () => json(200, { ...sampleEndpoint, signingSecret: "whsec_rotated" }) },
      { method: "GET", path: /\/subscriptions$/, respond: () => json(200, []) },
      { method: "GET", path: /\/v1\/endpoints\/ep_/, respond: () => json(200, sampleEndpoint) },
    ]);
    const user = userEvent.setup();
    renderAt(<EndpointDetail />, { route: `/app/endpoints/${sampleEndpoint.id}`, path: "/app/endpoints/:id" });

    await user.click(await screen.findByRole("button", { name: /Rotate secret/ }));
    expect(requests.some((r) => r.method === "POST")).toBe(false);
    await user.click(screen.getByRole("button", { name: "Yes, rotate" }));

    expect(await screen.findByText("whsec_rotated")).toBeInTheDocument();
    expect(screen.getByText(/previous secret keeps signing alongside it for 24 hours/)).toBeInTheDocument();
  });

  it("links an endpoint to its deliveries", async () => {
    mockFetch([
      { method: "GET", path: /\/subscriptions$/, respond: () => json(200, []) },
      { method: "GET", path: /\/v1\/endpoints\/ep_/, respond: () => json(200, sampleEndpoint) },
    ]);
    renderAt(<EndpointDetail />, { route: `/app/endpoints/${sampleEndpoint.id}`, path: "/app/endpoints/:id" });
    expect(await screen.findByRole("link", { name: "Deliveries" })).toHaveAttribute("href", `/app/deliveries?endpointId=${sampleEndpoint.id}`);
  });
});

