import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { EndpointNew } from "./EndpointNew";
import { EndpointDetail } from "./EndpointDetail";
import { EndpointsList } from "./EndpointsList";
import { json, mockFetch, renderAt, sampleEndpoint } from "../../test/utils";

describe("EndpointNew", () => {
  it("shows the server's URL validation error next to the URL field", async () => {
    mockFetch([
      {
        method: "POST",
        path: /\/v1\/endpoints$/,
        respond: () =>
          json(400, {
            title: "One or more validation errors occurred.",
            status: 400,
            errors: { url: ["This address is private or reserved. Use a public https URL."] },
          }),
      },
    ]);
    const user = userEvent.setup();
    renderAt(<EndpointNew />, { route: "/app/endpoints/new", path: "/app/endpoints/new" });

    await user.type(screen.getByLabelText("URL"), "https://10.0.0.5/hook");
    await user.click(screen.getByRole("button", { name: "Create endpoint" }));

    const url = screen.getByLabelText("URL");
    await waitFor(() => expect(url).toHaveAttribute("aria-invalid", "true"));
    expect(url).toHaveAccessibleDescription(/private or reserved/);
    expect(screen.getByRole("alert")).toHaveTextContent("The endpoint was not saved");
  });

  it("requires a URL before calling the API", async () => {
    const { requests } = mockFetch([]);
    const user = userEvent.setup();
    renderAt(<EndpointNew />, { route: "/app/endpoints/new", path: "/app/endpoints/new" });

    await user.click(screen.getByRole("button", { name: "Create endpoint" }));

    expect(screen.getByLabelText("URL")).toHaveAccessibleDescription(/Enter the URL/);
    expect(requests).toHaveLength(0);
  });

  it("creates the endpoint and sends the typed fields", async () => {
    const { requests } = mockFetch([{ method: "POST", path: /\/v1\/endpoints$/, respond: () => json(201, sampleEndpoint) }]);
    const user = userEvent.setup();
    renderAt(<EndpointNew />, { route: "/app/endpoints/new", path: "/app/endpoints/new" });

    await user.type(screen.getByLabelText("URL"), "https://api.example.com/hooks");
    await user.selectOptions(screen.getByLabelText("Retry policy"), "demo-fast");
    await user.click(screen.getByRole("button", { name: "Create endpoint" }));

    expect(await screen.findByText("Navigated away")).toBeInTheDocument();
    expect(requests[0]?.body).toEqual({
      url: "https://api.example.com/hooks",
      description: null,
      timeoutMs: 10000,
      retryPolicy: "demo-fast",
    });
  });
});

describe("EndpointsList", () => {
  it("shows an honest empty state", async () => {
    mockFetch([{ method: "GET", path: /\/v1\/endpoints/, respond: () => json(200, { data: [], nextCursor: null }) }]);
    renderAt(<EndpointsList />, { route: "/app/endpoints", path: "/app/endpoints" });

    expect(await screen.findByRole("heading", { name: "No endpoints yet" })).toBeInTheDocument();
  });

  it("pages with the cursor from the previous response", async () => {
    const { requests } = mockFetch([
      {
        method: "GET",
        path: /cursor=next1/,
        respond: () => json(200, { data: [{ ...sampleEndpoint, id: "ep_old", url: "https://old.example.com/" }], nextCursor: null }),
      },
      { method: "GET", path: /\/v1\/endpoints\?limit=20$/, respond: () => json(200, { data: [sampleEndpoint], nextCursor: "next1" }) },
    ]);
    const user = userEvent.setup();
    renderAt(<EndpointsList />, { route: "/app/endpoints", path: "/app/endpoints" });

    await user.click(await screen.findByRole("button", { name: /Older/ }));

    expect(await screen.findByText("https://old.example.com/")).toBeInTheDocument();
    expect(requests.at(-1)?.url).toContain("cursor=next1");
    expect(screen.getByRole("button", { name: /Newer/ })).toBeEnabled();
  });

  it("shows an error state when the service is down", async () => {
    mockFetch([{ method: "GET", path: /\/v1\/endpoints/, respond: () => new Response(null, { status: 500 }) }]);
    renderAt(<EndpointsList />, { route: "/app/endpoints", path: "/app/endpoints" });

    expect(await screen.findByRole("alert")).toHaveTextContent("Can't reach the Webhook Service");
  });
});

describe("EndpointDetail", () => {
  const route = { route: `/app/endpoints/${sampleEndpoint.id}`, path: "/app/endpoints/:id" };

  function detailRoutes(extra: Parameters<typeof mockFetch>[0] = []) {
    return mockFetch([
      ...extra,
      { method: "GET", path: /\/subscriptions$/, respond: () => json(200, [{ id: "sub_1", endpointId: sampleEndpoint.id, eventType: "invoice.paid", createdAt: "" }]) },
      { method: "GET", path: /\/v1\/endpoints\/ep_/, respond: () => json(200, sampleEndpoint) },
    ]);
  }

  it("asks for confirmation before deleting", async () => {
    const { requests } = detailRoutes([{ method: "DELETE", path: /\/v1\/endpoints\/ep_[^/]+$/, respond: () => new Response(null, { status: 204 }) }]);
    const user = userEvent.setup();
    renderAt(<EndpointDetail />, route);

    await user.click(await screen.findByRole("button", { name: /Delete endpoint/ }));
    expect(requests.some((r) => r.method === "DELETE")).toBe(false);

    const confirm = screen.getByRole("button", { name: "Yes, delete" });
    expect(confirm).toHaveFocus();
    await user.click(confirm);

    expect(await screen.findByText("Navigated away")).toBeInTheDocument();
    expect(requests.filter((r) => r.method === "DELETE")).toHaveLength(1);
  });

  it("can cancel the delete", async () => {
    detailRoutes();
    const user = userEvent.setup();
    renderAt(<EndpointDetail />, route);

    await user.click(await screen.findByRole("button", { name: /Delete endpoint/ }));
    await user.click(screen.getByRole("button", { name: "Cancel" }));

    expect(screen.queryByRole("button", { name: "Yes, delete" })).not.toBeInTheDocument();
  });

  it("disables the endpoint with a PATCH", async () => {
    const { requests } = detailRoutes([
      { method: "PATCH", path: /\/v1\/endpoints\/ep_/, respond: () => json(200, { ...sampleEndpoint, enabled: false }) },
    ]);
    const user = userEvent.setup();
    renderAt(<EndpointDetail />, route);

    await user.click(await screen.findByRole("button", { name: "Disable" }));

    expect(await screen.findByText(/Endpoint disabled/)).toBeInTheDocument();
    expect(requests.find((r) => r.method === "PATCH")?.body).toEqual({ enabled: false });
    expect(screen.getByRole("button", { name: "Enable" })).toBeInTheDocument();
  });

  it("sends only changed fields when editing", async () => {
    const { requests } = detailRoutes([
      { method: "PATCH", path: /\/v1\/endpoints\/ep_/, respond: () => json(200, { ...sampleEndpoint, description: null }) },
    ]);
    const user = userEvent.setup();
    renderAt(<EndpointDetail />, route);

    await user.click(await screen.findByRole("button", { name: "Edit" }));
    await user.clear(screen.getByLabelText(/Description/));
    await user.click(screen.getByRole("button", { name: "Save changes" }));

    expect(await screen.findByText("Changes saved.")).toBeInTheDocument();
    expect(requests.find((r) => r.method === "PATCH")?.body).toEqual({ description: "" });
  });

  it("shows a 409 when the subscription already exists, and removes subscriptions", async () => {
    const { requests } = detailRoutes([
      {
        method: "POST",
        path: /\/subscriptions$/,
        respond: () => json(409, { title: "Already subscribed", status: 409, detail: "This endpoint is already subscribed to 'invoice.paid'." }),
      },
      { method: "DELETE", path: /\/subscriptions\/sub_1$/, respond: () => new Response(null, { status: 204 }) },
    ]);
    const user = userEvent.setup();
    renderAt(<EndpointDetail />, route);

    const list = await screen.findByRole("list", { name: "Subscribed event types" });
    expect(within(list).getByText("invoice.paid")).toBeInTheDocument();

    await user.type(screen.getByLabelText("Event type"), "invoice.paid");
    await user.click(screen.getByRole("button", { name: "Add subscription" }));
    expect(await screen.findByText(/already subscribed/)).toBeInTheDocument();
    expect(screen.getByLabelText("Event type")).toHaveAttribute("aria-invalid", "true");

    await user.click(screen.getByRole("button", { name: "Remove subscription invoice.paid" }));
    await waitFor(() => expect(screen.getByText(/No subscriptions yet/)).toBeInTheDocument());
    expect(requests.some((r) => r.method === "DELETE" && r.url.endsWith("/subscriptions/sub_1"))).toBe(true);
  });

  it("explains a 404 without leaking whether the id exists elsewhere", async () => {
    mockFetch([
      { method: "GET", path: /\/v1\/endpoints\/ep_/, respond: () => json(404, { title: "Not Found", status: 404 }) },
    ]);
    renderAt(<EndpointDetail />, route);

    expect(await screen.findByRole("heading", { name: "Endpoint not found" })).toBeInTheDocument();
  });
});
