import { describe, expect, it, vi } from "vitest";
import { ApiError, AUTHORIZATION_HEADER, request } from "./client";
import { sendEvent } from "./events";
import { countEndpoints } from "./endpoints";
import { clearSession, getSession, isValidApiKey, saveSession, sessionFromKey } from "./session";
import { TEST_API_KEY } from "../test/setup";
import { json, mockFetch } from "../test/utils";

describe("request", () => {
  it("sends the session's API key as a Bearer token", async () => {
    const { requests } = mockFetch([{ method: "GET", path: /\/v1\/endpoints$/, respond: () => json(200, { data: [], nextCursor: null }) }]);

    await request("/v1/endpoints");

    expect(requests[0]?.headers[AUTHORIZATION_HEADER]).toBe(`Bearer ${TEST_API_KEY}`);
  });

  it("sends no credentials when signed out or when asked not to", async () => {
    const { requests } = mockFetch([{ method: "POST", path: /\/v1\/sandbox$/, respond: () => json(201, {}) }]);

    await request("/v1/sandbox", { method: "POST", tenant: false });
    clearSession();
    await request("/v1/sandbox", { method: "POST" });

    expect(requests.map((r) => r.headers[AUTHORIZATION_HEADER])).toEqual([undefined, undefined]);
  });

  it("explains a 401 and keeps Retry-After from a 429", async () => {
    mockFetch([
      { method: "GET", path: /\/v1\/events$/, respond: () => json(401, { status: 401 }) },
      { method: "GET", path: /\/v1\/deliveries$/, respond: () => json(429, { title: "Too many requests" }, { "Retry-After": "2" }) },
    ]);

    const unauthenticated = (await request("/v1/events").catch((e: unknown) => e)) as ApiError;
    const limited = (await request("/v1/deliveries").catch((e: unknown) => e)) as ApiError;

    expect(unauthenticated.isUnauthenticated).toBe(true);
    expect(unauthenticated.message).toMatch(/API key/);
    expect(limited.retryAfterSeconds).toBe(2);
  });

  it("turns validation Problem Details into an ApiError with field errors", async () => {
    mockFetch([
      {
        method: "POST",
        path: /\/v1\/endpoints$/,
        respond: () =>
          json(400, {
            title: "One or more validation errors occurred.",
            status: 400,
            errors: { url: ["Use https://. Plain http is only allowed for configured development hosts."] },
          }),
      },
    ]);

    const error = await request("/v1/endpoints", { method: "POST", body: { url: "http://x" } }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    const apiError = error as ApiError;
    expect(apiError.status).toBe(400);
    expect(apiError.fieldErrors.url?.[0]).toMatch(/Use https/);
  });

  it("uses the Problem Details detail as the message", async () => {
    mockFetch([
      {
        method: "POST",
        path: /\/v1\/events$/,
        respond: () => json(409, { title: "Idempotency key already used", status: 409, detail: "Use a new key for a new event." }),
      },
    ]);

    await expect(request("/v1/events", { method: "POST", body: {} })).rejects.toMatchObject({
      status: 409,
      message: "Use a new key for a new event.",
    });
  });

  it("reports the service as unreachable when fetch fails", async () => {
    vi.stubGlobal("fetch", vi.fn().mockRejectedValue(new TypeError("Failed to fetch")));

    const error = (await request("/v1/events").catch((e: unknown) => e)) as ApiError;

    expect(error.status).toBe(0);
    expect(error.isUnreachable).toBe(true);
    expect(error.message).toMatch(/localhost:5100/);
  });

  it("treats the dev proxy's empty 500 as unreachable", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response(null, { status: 500 })));

    const error = (await request("/v1/events").catch((e: unknown) => e)) as ApiError;

    expect(error.isUnreachable).toBe(true);
  });

  it("returns undefined for 204 No Content", async () => {
    mockFetch([{ method: "DELETE", path: /\/v1\/endpoints\/ep_1$/, respond: () => new Response(null, { status: 204 }) }]);

    const response = await request("/v1/endpoints/ep_1", { method: "DELETE" });

    expect(response.status).toBe(204);
    expect(response.data).toBeUndefined();
  });
});

describe("sendEvent", () => {
  it("sends the Idempotency-Key and reports a replayed response", async () => {
    const { requests } = mockFetch([
      {
        method: "POST",
        path: /\/v1\/events$/,
        respond: () =>
          json(
            202,
            { id: "evt_1", eventType: "invoice.paid", acceptedAt: "2026-10-20T10:00:00Z", deliveries: [] },
            { "Idempotent-Replayed": "true", Location: "/v1/events/evt_1" },
          ),
      },
    ]);

    const result = await sendEvent({ eventType: "invoice.paid", payload: { a: 1 } }, "key-1");

    expect(requests[0]?.headers["Idempotency-Key"]).toBe("key-1");
    expect(requests[0]?.body).toEqual({ eventType: "invoice.paid", payload: { a: 1 } });
    expect(result).toMatchObject({ status: 202, replayed: true, location: "/v1/events/evt_1" });
  });

  it("omits the header when no key is given", async () => {
    const { requests } = mockFetch([
      { method: "POST", path: /\/v1\/events$/, respond: () => json(202, { id: "evt_1", eventType: "a.b", acceptedAt: "", deliveries: [] }) },
    ]);

    const result = await sendEvent({ eventType: "a.b", payload: {} });

    expect(requests[0]?.headers["Idempotency-Key"]).toBeUndefined();
    expect(result.replayed).toBe(false);
  });
});

describe("countEndpoints", () => {
  it("walks cursor pages and counts enabled endpoints", async () => {
    const page = (enabled: boolean[], next: string | null) =>
      json(200, { data: enabled.map((e, i) => ({ id: `ep_${i}`, enabled: e })), nextCursor: next });
    const { requests } = mockFetch([
      { method: "GET", path: /cursor=c2/, respond: () => page([false], null) },
      { method: "GET", path: /\/v1\/endpoints\?limit=100$/, respond: () => page([true, true], "c2") },
    ]);

    await expect(countEndpoints()).resolves.toEqual({ total: 3, enabled: 2, capped: false });
    expect(requests).toHaveLength(2);
  });

  it("stops at the page cap and says so", async () => {
    mockFetch([{ method: "GET", path: /\/v1\/endpoints/, respond: () => json(200, { data: [{ id: "ep", enabled: true }], nextCursor: "more" }) }]);

    await expect(countEndpoints(2)).resolves.toEqual({ total: 2, enabled: 2, capped: true });
  });
});

describe("session", () => {
  it("accepts only well-formed RelayGrid keys", () => {
    expect(isValidApiKey(TEST_API_KEY)).toBe(true);
    expect(isValidApiKey("rg_short_key")).toBe(false);
    expect(() => sessionFromKey("sk_live_123")).toThrow(/rg_/);
    expect(sessionFromKey(` ${TEST_API_KEY} `)).toMatchObject({ apiKey: TEST_API_KEY, prefix: "rg_abcdefghijkl", kind: "key" });
  });

  it("forgets an expired sandbox and ignores corrupted storage", () => {
    saveSession({ apiKey: TEST_API_KEY, prefix: "rg_abcdefghijkl", kind: "sandbox", expiresAt: "2020-01-01T00:00:00Z" });
    expect(getSession()).toBeNull();
    sessionStorage.setItem("relaygrid.session", "garbage");
    expect(getSession()).toBeNull();
  });

  it("is kept in sessionStorage, never localStorage", () => {
    expect(getSession()?.apiKey).toBe(TEST_API_KEY);
    expect(JSON.stringify({ ...localStorage })).not.toContain(TEST_API_KEY);
  });
});
