import { request } from "./client";
import type { Delivery, DeliveryDetail, DeliveryState, Page } from "./types";

export interface DeliveryFilters {
  states?: DeliveryState[];
  endpointId?: string | null;
  eventId?: string | null;
}

export async function listDeliveries(
  params: DeliveryFilters & { limit?: number; cursor?: string | null } = {},
  signal?: AbortSignal,
) {
  const search = new URLSearchParams();
  if (params.limit !== undefined) search.set("limit", String(params.limit));
  if (params.cursor) search.set("cursor", params.cursor);
  if (params.states && params.states.length > 0) search.set("state", params.states.join(","));
  if (params.endpointId) search.set("endpointId", params.endpointId);
  if (params.eventId) search.set("eventId", params.eventId);
  const query = search.toString();
  return (await request<Page<Delivery>>(`/v1/deliveries${query ? `?${query}` : ""}`, { signal })).data;
}

export async function getDelivery(id: string, signal?: AbortSignal) {
  return (await request<DeliveryDetail>(`/v1/deliveries/${encodeURIComponent(id)}`, { signal })).data;
}

/** 202: back to pending under a new replay generation. 409 unless failed or dead-lettered (or the endpoint is inactive). */
export async function replayDelivery(id: string) {
  return (await request<Delivery>(`/v1/deliveries/${encodeURIComponent(id)}:replay`, { method: "POST" })).data;
}

/** 200: cancelled. 409 unless pending or retrying. */
export async function cancelDelivery(id: string) {
  return (await request<Delivery>(`/v1/deliveries/${encodeURIComponent(id)}:cancel`, { method: "POST" })).data;
}
