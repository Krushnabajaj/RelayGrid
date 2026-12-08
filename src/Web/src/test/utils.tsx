import type { ReactElement } from "react";
import { render } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router";
import { QueryClient } from "@tanstack/react-query";
import { vi } from "vitest";
import { AppProviders } from "../AppProviders";

export interface RecordedRequest {
  method: string;
  url: string;
  headers: Record<string, string>;
  body: unknown;
}

type Responder = (req: RecordedRequest) => Response | Promise<Response>;

export interface Route_ {
  method: string;
  path: RegExp;
  respond: Responder;
}

export function json(status: number, body: unknown, headers: Record<string, string> = {}): Response {
  const type = status >= 400 ? "application/problem+json" : "application/json";
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": type, ...headers } });
}

/** Replaces global fetch with a tiny router. Unmatched requests fail the test loudly. */
export function mockFetch(routes: Route_[]) {
  const requests: RecordedRequest[] = [];
  const fn = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === "string" ? input : input instanceof URL ? input.toString() : input.url;
    const headers = Object.fromEntries(Object.entries((init?.headers as Record<string, string>) ?? {}));
    const req: RecordedRequest = {
      method: init?.method ?? "GET",
      url,
      headers,
      body: typeof init?.body === "string" ? JSON.parse(init.body) : undefined,
    };
    requests.push(req);
    const route = routes.find((r) => r.method === req.method && r.path.test(url));
    if (!route) throw new Error(`Unexpected request ${req.method} ${url}`);
    return route.respond(req);
  });
  vi.stubGlobal("fetch", fn);
  return { fn, requests };
}

export function renderAt(ui: ReactElement, { route, path }: { route: string; path: string }) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  return render(
    <AppProviders queryClient={queryClient}>
      <MemoryRouter initialEntries={[route]}>
        <Routes>
          <Route path={path} element={ui} />
          <Route path="*" element={<p>Navigated away</p>} />
        </Routes>
      </MemoryRouter>
    </AppProviders>,
  );
}

export const sampleEndpoint = {
  id: "ep_0199f6a0000070008000000000000aaa",
  url: "https://api.example.com/hooks",
  description: "Billing receiver",
  enabled: true,
  timeoutMs: 10000,
  retryPolicy: "standard" as const,
  createdAt: "2026-10-20T10:00:00Z",
  updatedAt: "2026-10-20T10:00:00Z",
};
