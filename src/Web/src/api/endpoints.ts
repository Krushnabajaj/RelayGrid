import { request } from "./client";
import type { CreateEndpointRequest, Endpoint, Page, Subscription, UpdateEndpointRequest } from "./types";

export const ENDPOINT_PAGE_MAX = 100;

const enc = encodeURIComponent;

function pageQuery(params: { limit?: number; cursor?: string | null }): string {
  const search = new URLSearchParams();
  if (params.limit !== undefined) search.set("limit", String(params.limit));
  if (params.cursor) search.set("cursor", params.cursor);
  const text = search.toString();
  return text ? `?${text}` : "";
}

export async function listEndpoints(params: { limit?: number; cursor?: string | null } = {}, signal?: AbortSignal) {
  return (await request<Page<Endpoint>>(`/v1/endpoints${pageQuery(params)}`, { signal })).data;
}

export async function getEndpoint(id: string, signal?: AbortSignal) {
  return (await request<Endpoint>(`/v1/endpoints/${enc(id)}`, { signal })).data;
}

export async function createEndpoint(body: CreateEndpointRequest) {
  return (await request<Endpoint>("/v1/endpoints", { method: "POST", body })).data;
}

export async function updateEndpoint(id: string, body: UpdateEndpointRequest) {
  return (await request<Endpoint>(`/v1/endpoints/${enc(id)}`, { method: "PATCH", body })).data;
}

export async function deleteEndpoint(id: string) {
  await request<void>(`/v1/endpoints/${enc(id)}`, { method: "DELETE" });
}

export async function listSubscriptions(endpointId: string, signal?: AbortSignal) {
  return (await request<Subscription[]>(`/v1/endpoints/${enc(endpointId)}/subscriptions`, { signal })).data;
}

export async function createSubscription(endpointId: string, eventType: string) {
  return (
    await request<Subscription>(`/v1/endpoints/${enc(endpointId)}/subscriptions`, { method: "POST", body: { eventType } })
  ).data;
}

export async function deleteSubscription(endpointId: string, subscriptionId: string) {
  await request<void>(`/v1/endpoints/${enc(endpointId)}/subscriptions/${enc(subscriptionId)}`, { method: "DELETE" });
}

/** Issues a new signing secret (returned once). The old one keeps signing for 24 h alongside it. */
export async function rotateSecret(endpointId: string) {
  return (await request<Endpoint>(`/v1/endpoints/${enc(endpointId)}/secret:rotate`, { method: "POST" })).data;
}

/**
 * Counts endpoints by walking pages (the API has no count yet). Stops after `maxPages` pages and
 * reports `capped` so the UI can say "at least N" instead of inventing a total.
 */
export async function countEndpoints(maxPages = 10, signal?: AbortSignal) {
  let cursor: string | null = null;
  let total = 0;
  let enabled = 0;
  for (let page = 0; page < maxPages; page++) {
    const result: Page<Endpoint> = await listEndpoints({ limit: ENDPOINT_PAGE_MAX, cursor }, signal);
    total += result.data.length;
    enabled += result.data.filter((e) => e.enabled).length;
    cursor = result.nextCursor;
    if (!cursor) return { total, enabled, capped: false };
  }
  return { total, enabled, capped: true };
}
