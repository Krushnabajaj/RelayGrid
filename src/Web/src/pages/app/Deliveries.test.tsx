import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { DeliveriesList } from "./DeliveriesList";
import { DeliveryDetail } from "./DeliveryDetail";
import { json, mockFetch, renderAt } from "../../test/utils";
import type { Attempt, Delivery } from "../../api/types";

const delivery: Delivery = {
  id: "dlv_1",
  eventId: "evt_1",
  eventType: "order.created",
  endpointId: "ep_1",
  endpointUrl: "http://localhost:5199/hook",
  state: "dead_lettered",
  attemptCount: 2,
  replayGeneration: 0,
  lastStatusCode: 503,
  lastError: "Service unavailable",
  nextAttemptAt: null,
  createdAt: "2026-10-20T10:00:00Z",
  updatedAt: "2026-10-20T10:00:10Z",
  completedAt: "2026-10-20T10:00:10Z",
};

function attempt(n: number, overrides: Partial<Attempt> = {}): Attempt {
  return {
    id: `att_${n}`,
    replayGeneration: 0,
    attemptNumber: n,
    outcome: "retryable",
    statusCode: 503,
    durationMs: 120,
    errorKind: "http_status",
    errorMessage: "Service unavailable",
    responseSnippet: '{"error":"down"}',
    startedAt: `2026-10-20T10:00:0${n}Z`,
    finishedAt: `2026-10-20T10:00:0${n}Z`,
    superseded: false,
    traceId: null,
    ...overrides,
  };
}

describe("DeliveriesList", () => {
  it("filters by state through the URL and the API", async () => {
    const { requests } = mockFetch([
      { method: "GET", path: /\/v1\/deliveries/, respond: () => json(200, { data: [delivery], nextCursor: null }) },
    ]);
    const user = userEvent.setup();
    renderAt(<DeliveriesList />, { route: "/app/deliveries", path: "/app/deliveries" });

    expect(await screen.findByRole("link", { name: "dlv_1" })).toHaveAttribute("href", "/app/deliveries/dlv_1");
    await user.click(screen.getByRole("checkbox", { name: "Failed" }));
    await user.click(screen.getByRole("checkbox", { name: "Dead-lettered" }));

    await waitFor(() => expect(requests.at(-1)?.url).toContain("state=failed%2Cdead_lettered"));
    expect(screen.getByRole("checkbox", { name: "Failed" })).toBeChecked();
  });

  it("reads endpoint filters from the URL and shows the server's validation message", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/deliveries/,
        respond: () => json(400, { title: "One or more validation errors occurred.", status: 400, errors: { endpointId: ["Use an endpoint id such as ep_…"] } }),
      },
    ]);
    renderAt(<DeliveriesList />, { route: "/app/deliveries?endpointId=bogus", path: "/app/deliveries" });

    const input = await screen.findByLabelText(/Endpoint id/);
    expect(input).toHaveValue("bogus");
    await waitFor(() => expect(input).toHaveAccessibleDescription(/ep_…/));
  });

  it("says when filters match nothing", async () => {
    mockFetch([{ method: "GET", path: /\/v1\/deliveries/, respond: () => json(200, { data: [], nextCursor: null }) }]);
    renderAt(<DeliveriesList />, { route: "/app/deliveries?state=cancelled", path: "/app/deliveries" });

    expect(await screen.findByRole("heading", { name: "No deliveries match these filters" })).toBeInTheDocument();
  });
});

describe("DeliveryDetail", () => {
  const route = { route: "/app/deliveries/dlv_1", path: "/app/deliveries/:id" };

  it("shows the attempt timeline with outcomes, status codes and response snippets", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/deliveries\/dlv_1$/,
        respond: () => json(200, { delivery, attempts: [attempt(1), attempt(2, { outcome: "unknown", statusCode: null, superseded: true, traceId: "4bf92f3577b34da6a3ce929d0e0e4736" })] }),
      },
    ]);
    renderAt(<DeliveryDetail />, route);

    expect(await screen.findByText("Attempt 1")).toBeInTheDocument();
    expect(screen.getByText("Retryable")).toBeInTheDocument();
    expect(screen.getByText("Unknown")).toBeInTheDocument();
    expect(screen.getByText("HTTP 503")).toBeInTheDocument();
    expect(screen.getByText("Superseded")).toBeInTheDocument();
    expect(screen.getAllByText("Response body (first bytes)")).toHaveLength(2);
    expect(screen.getByText("4bf92f3577b34da6a3ce929d0e0e4736")).toBeInTheDocument();
  });

  it("replays a dead-lettered delivery", async () => {
    let replayed = false;
    const { requests } = mockFetch([
      {
        method: "POST",
        path: /\/v1\/deliveries\/dlv_1:replay$/,
        respond: () => {
          replayed = true;
          return json(202, { ...delivery, state: "pending", replayGeneration: 1, completedAt: null });
        },
      },
      {
        method: "GET",
        path: /\/v1\/deliveries\/dlv_1$/,
        respond: () =>
          json(200, { delivery: replayed ? { ...delivery, state: "pending", replayGeneration: 1, completedAt: null } : delivery, attempts: [attempt(1)] }),
      },
    ]);
    const user = userEvent.setup();
    renderAt(<DeliveryDetail />, route);

    await user.click(await screen.findByRole("button", { name: "Replay delivery" }));

    expect(await screen.findByText(/under replay generation 1/)).toBeInTheDocument();
    expect(requests.filter((r) => r.method === "POST")).toHaveLength(1);
    await waitFor(() => expect(screen.getByText("Pending")).toBeInTheDocument());
    expect(screen.queryByRole("button", { name: "Replay delivery" })).not.toBeInTheDocument();
  });

  it("shows the 409 Problem Details when a replay is refused", async () => {
    mockFetch([
      {
        method: "POST",
        path: /:replay$/,
        respond: () => json(409, { title: "Endpoint inactive", status: 409, detail: "Enable the endpoint (or restore it) before replaying deliveries to it." }),
      },
      { method: "GET", path: /\/v1\/deliveries\/dlv_1$/, respond: () => json(200, { delivery, attempts: [] }) },
    ]);
    const user = userEvent.setup();
    renderAt(<DeliveryDetail />, route);

    await user.click(await screen.findByRole("button", { name: "Replay delivery" }));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Endpoint inactive");
    expect(alert).toHaveTextContent("Enable the endpoint");
  });

  it("cancels a retrying delivery only after confirmation, and shows the scheduled retry", async () => {
    const retrying = { ...delivery, state: "retrying" as const, completedAt: null, nextAttemptAt: "2026-10-20T10:01:00Z" };
    let cancelled = false;
    const { requests } = mockFetch([
      {
        method: "POST",
        path: /:cancel$/,
        respond: () => {
          cancelled = true;
          return json(200, { ...retrying, state: "cancelled" });
        },
      },
      {
        method: "GET",
        path: /\/v1\/deliveries\/dlv_1$/,
        respond: () => json(200, { delivery: cancelled ? { ...retrying, state: "cancelled", nextAttemptAt: null } : retrying, attempts: [attempt(1)] }),
      },
    ]);
    const user = userEvent.setup();
    renderAt(<DeliveryDetail />, route);

    expect(await screen.findByText("Attempt 2 scheduled")).toBeInTheDocument();
    expect(screen.getByText(/Refreshing every 3 s/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Cancel delivery/ }));
    expect(requests.some((r) => r.method === "POST")).toBe(false);
    const confirm = screen.getByRole("button", { name: "Yes, cancel" });
    expect(confirm).toHaveFocus();
    await user.click(confirm);

    expect(await screen.findByText(/No further attempts will be made/)).toBeInTheDocument();
    const summary = screen.getByRole("region", { name: "Summary" });
    await waitFor(() => expect(within(summary).getByText("Cancelled")).toBeInTheDocument());
  });

  it("explains a 404", async () => {
    mockFetch([{ method: "GET", path: /\/v1\/deliveries\//, respond: () => json(404, { title: "Not Found", status: 404 }) }]);
    renderAt(<DeliveryDetail />, route);
    expect(await screen.findByRole("heading", { name: "Delivery not found" })).toBeInTheDocument();
  });
});
