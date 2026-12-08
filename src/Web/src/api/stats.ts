import { request } from "./client";
import type { QueueStats, StatsOverview, StatsWindow } from "./types";

/** Webhook Service: figures computed from stored attempts and deliveries for the caller's tenant. */
export async function getStatsOverview(window: StatsWindow, signal?: AbortSignal) {
  return (await request<StatsOverview>(`/v1/stats/overview?window=${window}`, { signal })).data;
}

/** Job Service (proxied to :5102): the caller's backlog. */
export async function getQueueStats(signal?: AbortSignal) {
  return (await request<QueueStats>("/v1/stats/queue", { signal })).data;
}
