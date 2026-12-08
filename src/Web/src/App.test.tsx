import { describe, expect, it } from "vitest";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { QueryClient } from "@tanstack/react-query";
import { App } from "./App";
import { AppProviders } from "./AppProviders";
import { json, mockFetch } from "./test/utils";
import { clearSession } from "./api/session";

function renderApp(route: string) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <AppProviders queryClient={queryClient}>
      <MemoryRouter initialEntries={[route]}>
        <App />
      </MemoryRouter>
    </AppProviders>,
  );
}

function emptyApi() {
  return mockFetch([
    { method: "GET", path: /\/health\/ready$/, respond: () => new Response("Healthy", { status: 200 }) },
    { method: "GET", path: /\/v1\//, respond: () => json(200, { data: [], nextCursor: null }) },
  ]);
}

describe("Landing page", () => {
  it("has the hero, both CTAs and no invented numbers", () => {
    renderApp("/");

    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent(/Deliver webhooks reliably/);
    expect(screen.getByRole("img", { name: "RelayGrid" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Try the demo/ })).toHaveAttribute("href", "/app/demo");
    expect(screen.getByRole("link", { name: "Read the architecture" })).toHaveAttribute("href", "/architecture");
    for (const name of ["HookRelay", "TaskForge", "Gatekeeper", "APIForge", "TracePilot"]) {
      expect(screen.getByRole("heading", { name })).toBeInTheDocument();
    }
    const text = document.body.textContent ?? "";
    expect(text).not.toMatch(/pricing|testimonial|99\.9|uptime/i);
  });

  it("renders the architecture page", () => {
    renderApp("/architecture");
    expect(screen.getByRole("heading", { level: 1, name: "How an event becomes a delivery." })).toBeInTheDocument();
    expect(screen.getByRole("table", { name: "Delivery states" })).toBeInTheDocument();
  });
});

describe("App shell", () => {
  it("keeps unbuilt screens out of the navigation", async () => {
    emptyApi();
    renderApp("/app");

    const rail = screen.getByRole("complementary", { name: "Primary" });
    const links = within(rail).getAllByRole("link").map((a) => a.textContent?.trim());
    expect(links).toEqual(
      expect.arrayContaining(["Overview", "Events", "Endpoints", "Deliveries", "Guided demo", "Simulator", "Jobs", "Observability", "Settings"]),
    );
    expect(within(rail).queryByRole("link", { name: "Policies" })).not.toBeInTheDocument();
    expect(await screen.findByRole("heading", { level: 1, name: "Overview" })).toBeInTheDocument();
  });

  it("keeps More highlighted in the mobile tab bar on the screens it leads to", () => {
    emptyApi();
    renderApp("/app/jobs");
    const tabs = screen.getAllByRole("navigation", { name: "Dashboard" }).at(-1)!;
    expect(within(tabs).getByRole("link", { name: "More" })).toHaveClass("active");
    expect(within(tabs).getByRole("link", { name: "Overview" })).not.toHaveClass("active");
  });

  it("marks the active rail item", async () => {
    emptyApi();
    renderApp("/app/events");

    const rail = screen.getByRole("complementary", { name: "Primary" });
    expect(within(rail).getByRole("link", { name: "Events" })).toHaveAttribute("aria-current", "page");
  });

  it("asks for a key when signed out, starts a sandbox and sends its key afterwards", async () => {
    clearSession();
    const sandboxKey = "rg_sandboxkeyab_" + "B".repeat(43);
    const { requests } = mockFetch([
      { method: "GET", path: /\/health\/ready$/, respond: () => new Response("Healthy", { status: 200 }) },
      {
        method: "POST",
        path: /\/v1\/sandbox$/,
        respond: () =>
          json(201, {
            tenantId: "0199f6a0-0000-7000-8000-0000000000aa",
            expiresAt: "2999-01-01T00:00:00Z",
            apiKey: sandboxKey,
            allowedDestinationBaseUrl: "http://localhost:5103",
            policy: { rateLimitPerSec: 2, burst: 20, dailyEventQuota: 500, maxPayloadBytes: 65536 },
          }),
      },
      { method: "GET", path: /\/v1\//, respond: () => json(200, { data: [], nextCursor: null }) },
    ]);
    const user = userEvent.setup();
    renderApp("/app/endpoints");

    expect(screen.getByRole("heading", { level: 1, name: "Connect to RelayGrid" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Start a sandbox" }));

    await screen.findByRole("heading", { name: "No endpoints yet" });
    expect(requests.find((r) => r.url.endsWith("/v1/sandbox"))?.headers.Authorization).toBeUndefined();
    expect(requests.filter((r) => r.url.includes("/v1/endpoints")).at(-1)?.headers.Authorization).toBe(`Bearer ${sandboxKey}`);
    expect(sessionStorage.getItem("relaygrid.session")).toContain(sandboxKey);
    expect(localStorage.getItem("relaygrid.session")).toBeNull();
  });

  it("rejects a malformed pasted key and accepts a valid one", async () => {
    clearSession();
    emptyApi();
    const user = userEvent.setup();
    renderApp("/app/endpoints");

    const input = screen.getByLabelText("API key");
    await user.type(input, "not-a-key");
    await user.click(screen.getByRole("button", { name: "Use this key" }));
    expect(screen.getByText(/doesn't look like a RelayGrid API key/)).toBeInTheDocument();

    await user.clear(input);
    await user.type(input, "rg_pastedkeyabc_" + "C".repeat(43));
    await user.click(screen.getByRole("button", { name: "Use this key" }));
    expect(await screen.findByRole("heading", { name: "No endpoints yet" })).toBeInTheDocument();
  });

  it("closes the key panel with Escape, and signing out returns to the connect card", async () => {
    emptyApi();
    const user = userEvent.setup();
    renderApp("/app/endpoints");

    const trigger = screen.getByRole("button", { name: /API key/ });
    await user.click(trigger);
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("button", { name: "Sign out" })).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();

    await user.click(trigger);
    await user.click(screen.getByRole("button", { name: "Sign out" }));
    expect(screen.getByRole("heading", { level: 1, name: "Connect to RelayGrid" })).toBeInTheDocument();
    expect(sessionStorage.getItem("relaygrid.session")).toBeNull();
  });

  it("cycles the theme through system, light and dark", async () => {
    emptyApi();
    const user = userEvent.setup();
    renderApp("/app/settings");

    const toggle = screen.getByRole("button", { name: /System theme/ });
    await user.click(toggle);
    expect(document.documentElement).toHaveAttribute("data-theme", "light");
    await user.click(screen.getByRole("button", { name: /Light theme/ }));
    expect(document.documentElement).toHaveAttribute("data-theme", "dark");
    expect(localStorage.getItem("relaygrid.theme")).toBe("dark");
    await user.click(screen.getByRole("button", { name: /Dark theme/ }));
    expect(document.documentElement).not.toHaveAttribute("data-theme");
  });

  it("shows a not-found page for unknown app routes", () => {
    emptyApi();
    renderApp("/app/nothing-here");
    expect(screen.getByRole("heading", { name: "Page not found" })).toBeInTheDocument();
  });
});
