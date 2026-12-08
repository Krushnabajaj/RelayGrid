import { IDEMPOTENCY_HEADER, REPLAYED_HEADER, request } from "./client";
import type { CreateEventRequest, EventAccepted, EventDetail, EventListItem, Page } from "./types";

export async function listEvents(
  params: { limit?: number; cursor?: string | null; eventType?: string | null } = {},
  signal?: AbortSignal,
) {
  const search = new URLSearchParams();
  if (params.limit !== undefined) search.set("limit", String(params.limit));
  if (params.cursor) search.set("cursor", params.cursor);
  if (params.eventType) search.set("eventType", params.eventType);
  const query = search.toString();
  return (await request<Page<EventListItem>>(`/v1/events${query ? `?${query}` : ""}`, { signal })).data;
}

/**
 * Counts events by walking pages (the API has no count yet). Stops after `maxPages` pages of 100 and
 * reports `capped` so the UI says "at least N" instead of inventing a total.
 */
export async function countEvents(maxPages = 10, signal?: AbortSignal) {
  let cursor: string | null = null;
  let total = 0;
  for (let page = 0; page < maxPages; page++) {
    const result: Page<EventListItem> = await listEvents({ limit: 100, cursor }, signal);
    total += result.data.length;
    cursor = result.nextCursor;
    if (!cursor) return { total, capped: false };
  }
  return { total, capped: true };
}

export async function getEvent(id: string, signal?: AbortSignal) {
  return (await request<EventDetail>(`/v1/events/${encodeURIComponent(id)}`, { signal })).data;
}

export interface SendEventResult {
  status: number;
  /** True when the service replayed the original response for a reused Idempotency-Key. */
  replayed: boolean;
  location: string | null;
  body: EventAccepted;
}

export async function sendEvent(body: CreateEventRequest, idempotencyKey?: string): Promise<SendEventResult> {
  const headers: Record<string, string> = {};
  if (idempotencyKey) headers[IDEMPOTENCY_HEADER] = idempotencyKey;
  const response = await request<EventAccepted>("/v1/events", { method: "POST", body, headers });
  return {
    status: response.status,
    replayed: response.headers.get(REPLAYED_HEADER) === "true",
    location: response.headers.get("Location"),
    body: response.data,
  };
}
