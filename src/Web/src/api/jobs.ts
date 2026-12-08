import { request } from "./client";
import type { Job, JobDetail, JobState, Page, Worker } from "./types";

// Job Service (TaskForge) on :5102, reached through the dev proxy. Paging passes `before` = the last job id seen;
// the response's nextCursor is that id.

export async function listJobs(
  params: { state?: JobState | null; limit?: number; before?: string | null } = {},
  signal?: AbortSignal,
) {
  const search = new URLSearchParams();
  if (params.limit !== undefined) search.set("limit", String(params.limit));
  if (params.state) search.set("state", params.state);
  if (params.before) search.set("before", params.before);
  const query = search.toString();
  return (await request<Page<Job>>(`/v1/jobs${query ? `?${query}` : ""}`, { signal })).data;
}

export async function getJob(id: string, signal?: AbortSignal) {
  return (await request<JobDetail>(`/v1/jobs/${encodeURIComponent(id)}`, { signal })).data;
}

/** Workers are infrastructure, not tenant data: every tenant sees the same list. */
export async function listWorkers(signal?: AbortSignal) {
  return (await request<Worker[]>("/v1/workers", { signal })).data;
}
