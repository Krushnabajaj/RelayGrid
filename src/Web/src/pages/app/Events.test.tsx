import { describe, expect, it } from "vitest";
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { EventDetail } from "./EventDetail";
import { EventsList } from "./EventsList";
import { SendEvent, parsePayload } from "./SendEvent";
import { json, mockFetch, renderAt } from "../../test/utils";

const accepted = {
  id: "evt_0199f6a0000070008000000000000001",
  eventType: "invoice.paid",
  acceptedAt: "2026-10-20T10:00:00Z",
  deliveries: [{ id: "dlv_1", endpointId: "ep_1" }],
};

describe("parsePayload", () => {
  it("accepts objects and rejects arrays, scalars and broken JSON", () => {
    expect(parsePayload('{"a":1}')).toEqual({ ok: true, value: { a: 1 } });
    expect(parsePayload("[1]")).toMatchObject({ ok: false });
    expect(parsePayload("42")).toMatchObject({ ok: false });
    expect(parsePayload("{")).toMatchObject({ ok: false, message: expect.stringMatching(/not valid JSON/) });
    expect(parsePayload("  ")).toMatchObject({ ok: false });
  });
});

describe("SendEvent", () => {
  const route = { route: "/app/events/send", path: "/app/events/send" };

  it("blocks invalid JSON without calling the API", async () => {
    const { requests } = mockFetch([]);
    const user = userEvent.setup();
    renderAt(<SendEvent />, route);

    const payload = screen.getByLabelText("Payload (JSON object)");
    await user.clear(payload);
    await user.type(payload, "[[1]");
    await user.click(screen.getByRole("button", { name: "Send event" }));

    expect(payload).toHaveAttribute("aria-invalid", "true");
    expect(payload).toHaveAccessibleDescription(/JSON object/);
    expect(requests).toHaveLength(0);
  });

  it("shows the 202, then the replay header for the same key, then a 409 for a changed body", async () => {
    let calls = 0;
    const { requests } = mockFetch([
      {
        method: "POST",
        path: /\/v1\/events$/,
        respond: () => {
          calls += 1;
          if (calls === 1) return json(202, accepted, { Location: `/v1/events/${accepted.id}` });
          if (calls === 2) return json(202, accepted, { "Idempotent-Replayed": "true" });
          return json(409, {
            title: "Idempotency key already used",
            status: 409,
            detail: "This Idempotency-Key was already used for a different request. Use a new key for a new event.",
          });
        },
      },
    ]);
    const user = userEvent.setup();
    renderAt(<SendEvent />, route);

    await user.type(screen.getByLabelText(/Idempotency key/), "order-42");
    await user.click(screen.getByRole("button", { name: "Send event" }));
    expect(await screen.findByText("202 Accepted")).toBeInTheDocument();
    expect(screen.getByText(/Stored with 1 delivery/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: accepted.id })).toHaveAttribute("href", `/app/events/${accepted.id}`);

    await user.click(screen.getByRole("button", { name: "Send event" }));
    expect(await screen.findByText("202 Accepted (replayed)")).toBeInTheDocument();

    const payload = screen.getByLabelText("Payload (JSON object)");
    await user.clear(payload);
    await user.type(payload, '{{"changed": true}');
    await user.click(screen.getByRole("button", { name: "Send event" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("409 Idempotency key already used");

    expect(requests.map((r) => r.headers["Idempotency-Key"])).toEqual(["order-42", "order-42", "order-42"]);
    expect(screen.getByText("This session")).toBeInTheDocument();
  });

  it("maps validation errors to the matching fields", async () => {
    mockFetch([
      {
        method: "POST",
        path: /\/v1\/events$/,
        respond: () =>
          json(400, {
            title: "One or more validation errors occurred.",
            status: 400,
            errors: { eventType: ["Use lowercase words separated by dots, such as invoice.paid (at most 100 characters)."] },
          }),
      },
    ]);
    const user = userEvent.setup();
    renderAt(<SendEvent />, route);

    const type = screen.getByLabelText("Event type");
    await user.clear(type);
    await user.type(type, "Invoice Paid");
    await user.click(screen.getByRole("button", { name: "Send event" }));

    await waitFor(() => expect(type).toHaveAttribute("aria-invalid", "true"));
    expect(type).toHaveAccessibleDescription(/lowercase words/);
  });
});

describe("EventsList", () => {
  it("filters by event type through the API", async () => {
    const { requests } = mockFetch([
      {
        method: "GET",
        path: /\/v1\/events/,
        respond: (req) =>
          json(200, {
            data: req.url.includes("eventType=order.created")
              ? []
              : [{ id: "evt_a", eventType: "invoice.paid", payloadBytes: 40, occurredAt: "2026-10-20T10:00:00Z", acceptedAt: "2026-10-20T10:00:00Z", isSample: false }],
            nextCursor: null,
          }),
      },
    ]);
    const user = userEvent.setup();
    renderAt(<EventsList />, { route: "/app/events", path: "/app/events" });

    expect(await screen.findByRole("link", { name: "invoice.paid" })).toBeInTheDocument();
    await user.type(screen.getByLabelText("Event type"), "order.created");
    await user.click(screen.getByRole("button", { name: "Filter" }));

    expect(await screen.findByRole("heading", { name: "No order.created events" })).toBeInTheDocument();
    expect(requests.at(-1)?.url).toContain("eventType=order.created");
  });

  it("labels sample data", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/events/,
        respond: () =>
          json(200, {
            data: [{ id: "evt_s", eventType: "demo.seeded", payloadBytes: 2, occurredAt: "2026-10-20T10:00:00Z", acceptedAt: "2026-10-20T10:00:00Z", isSample: true }],
            nextCursor: null,
          }),
      },
    ]);
    renderAt(<EventsList />, { route: "/app/events", path: "/app/events" });

    expect(await screen.findByText("Sample data")).toBeInTheDocument();
  });
});

describe("EventDetail", () => {
  it("shows the derived status, pretty payload and deliveries", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/events\/evt_1$/,
        respond: () =>
          json(200, {
            id: "evt_1",
            eventType: "invoice.paid",
            status: "in_progress",
            payload: { invoiceId: "inv_123", amountCents: 4200 },
            payloadBytes: 41,
            idempotencyKey: "order-42",
            occurredAt: "2026-10-20T10:00:00Z",
            acceptedAt: "2026-10-20T10:00:01Z",
            isSample: false,
            deliveries: [
              { id: "dlv_1", endpointId: "ep_1", state: "pending", attemptCount: 0, lastStatusCode: null, createdAt: "2026-10-20T10:00:01Z", completedAt: null },
            ],
          }),
      },
    ]);
    renderAt(<EventDetail />, { route: "/app/events/evt_1", path: "/app/events/:id" });

    expect(await screen.findByText("In progress")).toBeInTheDocument();
    const payload = screen.getByLabelText("event payload");
    expect(payload.textContent).toContain('"invoiceId": "inv_123"');
    expect(screen.getByRole("button", { name: "Copy" })).toBeInTheDocument();

    const table = screen.getByRole("table", { name: "Deliveries of this event" });
    expect(within(table).getByText("Pending")).toBeInTheDocument();
    expect(within(table).getByRole("link", { name: "ep_1" })).toHaveAttribute("href", "/app/endpoints/ep_1");
    expect(screen.getByText(/Accepted is not delivered/)).toBeInTheDocument();
  });

  it("explains an event with no deliveries", async () => {
    mockFetch([
      {
        method: "GET",
        path: /\/v1\/events\/evt_2$/,
        respond: () =>
          json(200, {
            id: "evt_2",
            eventType: "user.created",
            status: "no_subscribers",
            payload: {},
            payloadBytes: 2,
            idempotencyKey: null,
            occurredAt: "2026-10-20T10:00:00Z",
            acceptedAt: "2026-10-20T10:00:00Z",
            isSample: false,
            deliveries: [],
          }),
      },
    ]);
    renderAt(<EventDetail />, { route: "/app/events/evt_2", path: "/app/events/:id" });

    expect(await screen.findByText("No subscribers")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "No deliveries" })).toBeInTheDocument();
  });
});
