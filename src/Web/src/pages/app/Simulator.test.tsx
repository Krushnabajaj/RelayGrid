import { describe, expect, it } from "vitest";
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { json, mockFetch, renderAt } from "../../test/utils";
import { Simulator } from "./Simulator";
import { SimulatorDetail } from "./SimulatorDetail";
import { Demo } from "./Demo";

const scenario = {
  id: "scn_0199f6a0000070008000000000000aaa",
  name: "Fails twice, then recovers",
  mode: "fail_first_n",
  params: { n: 2, status: 503 },
  verifySignature: true,
  hookUrl: "http://localhost:5103/hooks/scn_0199f6a0000070008000000000000aaa",
  expected: "Answers 503 to the first 2 requests, then 200.",
  receivedCount: 3,
  createdAt: "2026-10-20T10:00:00Z",
  expiresAt: "2026-10-21T10:00:00Z",
};

const summary = {
  expected: scenario.expected,
  received: 3,
  rejectedSignatures: 0,
  counted: 3,
  pending: 0,
  actualOutcomes: { "200": 1, "503": 2 },
  expectedOutcomes: { "200": 1, "503": 2 },
  mismatched: 0,
  matchesExpected: true,
  nextExpectedOutcome: "200",
};

const attempt = (n: number, status: number, outcome: string) => ({
  id: `att_${n}`,
  replayGeneration: 0,
  attemptNumber: n,
  outcome,
  statusCode: status,
  durationMs: 4,
  errorKind: status >= 400 ? "http_status" : null,
  errorMessage: null,
  responseSnippet: null,
  startedAt: `2026-10-20T10:00:0${n}Z`,
  finishedAt: `2026-10-20T10:00:0${n}Z`,
  superseded: false,
  traceId: null,
});

describe("Simulator", () => {
  it("creates a fail-first-n scenario with its parameters and lists scenarios", async () => {
    const { requests } = mockFetch([
      { method: "GET", path: /\/v1\/simulator\/scenarios\?/, respond: () => json(200, { data: [scenario], nextCursor: null }) },
      { method: "POST", path: /\/v1\/simulator\/scenarios$/, respond: () => json(201, scenario) },
    ]);
    const user = userEvent.setup();
    renderAt(<Simulator />, { route: "/app/simulator", path: "/app/simulator" });

    expect(await screen.findByRole("link", { name: scenario.name })).toHaveAttribute("href", `/app/simulator/${scenario.id}`);
    await user.click(screen.getByRole("button", { name: "Create scenario" }));

    expect(await screen.findByText(/Scenario "Fails twice, then recovers" created/)).toBeInTheDocument();
    expect(requests.find((r) => r.method === "POST")?.body).toEqual({
      name: "Fails twice, then recovers",
      mode: "fail_first_n",
      params: { n: 2, status: 503 },
      verifySignature: true,
    });
  });

  it("shows field errors from the Simulator next to the field", async () => {
    mockFetch([
      { method: "GET", path: /\/v1\/simulator\/scenarios\?/, respond: () => json(200, { data: [], nextCursor: null }) },
      { method: "POST", path: /\/v1\/simulator\/scenarios$/, respond: () => json(400, { status: 400, errors: { "params.n": ["Must be between 1 and 20."] } }) },
    ]);
    const user = userEvent.setup();
    renderAt(<Simulator />, { route: "/app/simulator", path: "/app/simulator" });

    const n = await screen.findByLabelText("Failures before success (n)");
    await user.clear(n);
    await user.type(n, "99");
    await user.click(screen.getByRole("button", { name: "Create scenario" }));

    expect(await screen.findByText("Must be between 1 and 20.")).toBeInTheDocument();
    expect(n).toHaveAttribute("aria-invalid", "true");
  });

  it("reports expected versus actual for a scenario", async () => {
    mockFetch([
      { method: "GET", path: /\/requests\?/, respond: () => json(200, { summary, data: [], nextCursor: null }) },
      { method: "GET", path: /\/v1\/simulator\/scenarios\/scn_/, respond: () => json(200, scenario) },
    ]);
    renderAt(<SimulatorDetail />, { route: `/app/simulator/${scenario.id}`, path: "/app/simulator/:id" });

    expect(await screen.findByText("Matches expectation")).toBeInTheDocument();
    expect(screen.getByText("1 × 200, 2 × 503")).toBeInTheDocument();
  });
});

describe("Guided demo", () => {
  it("wires endpoint, scenario and event together and shows the recovery", async () => {
    const secret = "whsec_" + "Z".repeat(32);
    const { requests } = mockFetch([
      {
        method: "GET",
        path: /\/v1\/endpoints\?/,
        respond: () => json(200, { data: [{ id: "ep_old", description: "Guided demo receiver (Failure Simulator)" }, { id: "ep_mine", description: "Mine" }], nextCursor: null }),
      },
      { method: "DELETE", path: /\/v1\/endpoints\/ep_old$/, respond: () => new Response(null, { status: 204 }) },
      { method: "POST", path: /\/v1\/endpoints$/, respond: () => json(201, { id: "ep_1", url: "http://localhost:5103/hooks/pending", signingSecret: secret }) },
      { method: "POST", path: /\/v1\/simulator\/scenarios$/, respond: () => json(201, scenario) },
      { method: "PATCH", path: /\/v1\/endpoints\/ep_1$/, respond: () => json(200, { id: "ep_1" }) },
      { method: "POST", path: /\/v1\/endpoints\/ep_1\/subscriptions$/, respond: () => json(201, { id: "sub_1" }) },
      // The event also reaches another endpoint of the tenant; the demo must watch its own delivery.
      {
        method: "POST",
        path: /\/v1\/events$/,
        respond: () => json(202, { id: "evt_1", eventType: "invoice.paid", acceptedAt: "", deliveries: [{ id: "dlv_other", endpointId: "ep_mine" }, { id: "dlv_1", endpointId: "ep_1" }] }),
      },
      {
        method: "GET",
        path: /\/v1\/deliveries\/dlv_1$/,
        respond: () =>
          json(200, {
            delivery: { id: "dlv_1", eventId: "evt_1", eventType: "invoice.paid", endpointId: "ep_1", endpointUrl: scenario.hookUrl, state: "succeeded", attemptCount: 3, replayGeneration: 0, lastStatusCode: 200, lastError: null, nextAttemptAt: null, createdAt: "", updatedAt: "", completedAt: "" },
            attempts: [attempt(1, 503, "retryable"), attempt(2, 503, "retryable"), attempt(3, 200, "success")],
          }),
      },
      { method: "GET", path: /\/requests\?/, respond: () => json(200, { summary, data: [], nextCursor: null }) },
    ]);
    const user = userEvent.setup();
    renderAt(<Demo />, { route: "/app/demo", path: "/app/demo" });

    await user.click(screen.getByRole("button", { name: /Run the demo/ }));

    expect(await screen.findByText("Recovered")).toBeInTheDocument();
    expect(await screen.findByText("Matches expectation")).toBeInTheDocument();
    const bodies = Object.fromEntries(requests.filter((r) => r.method !== "GET").map((r) => [`${r.method} ${new URL(r.url, "http://x").pathname}`, r.body]));
    expect(bodies["POST /v1/endpoints"]).toMatchObject({ url: "http://localhost:5103/hooks/pending", retryPolicy: "demo-fast" });
    expect(bodies["POST /v1/simulator/scenarios"]).toMatchObject({ mode: "fail_first_n", params: { n: 2, status: 503 }, signingSecret: secret });
    expect(bodies["PATCH /v1/endpoints/ep_1"]).toEqual({ url: scenario.hookUrl });
    expect(bodies["POST /v1/events"]).toMatchObject({ eventType: "invoice.paid" });
    expect(requests.find((r) => r.url.endsWith("/v1/events"))?.headers["Idempotency-Key"]).toMatch(/^demo-/);
    expect(requests.filter((r) => r.method === "DELETE").map((r) => r.url)).toEqual(["/v1/endpoints/ep_old"]);
  });

  it("stops at the failing step and says why", async () => {
    mockFetch([
      { method: "GET", path: /\/v1\/endpoints\?/, respond: () => json(200, { data: [], nextCursor: null }) },
      { method: "POST", path: /\/v1\/endpoints$/, respond: () => json(403, { title: "Destination not allowed for sandbox tenants", detail: "Only http://localhost:5103 is allowed." }) },
    ]);
    const user = userEvent.setup();
    renderAt(<Demo />, { route: "/app/demo", path: "/app/demo" });

    await user.click(screen.getByRole("button", { name: /Run the demo/ }));

    expect(await screen.findByText("Only http://localhost:5103 is allowed.")).toBeInTheDocument();
    expect(screen.getByText(/Failed:/)).toBeInTheDocument();
  });
});
