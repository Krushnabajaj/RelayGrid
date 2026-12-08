import { request } from "./client";
import type { Page } from "./types";

// Failure Simulator contracts (src/Services/FailureSimulator/.../Api/Contracts.cs), reached through the Gateway.

export type ScenarioMode = "always_ok" | "always_fail" | "fail_first_n" | "flaky_percent" | "slow" | "timeout" | "status_sequence";

export const SCENARIO_MODES: readonly { mode: ScenarioMode; label: string; help: string }[] = [
  { mode: "fail_first_n", label: "Fail first N, then succeed", help: "Answers an error status N times, then 200. Shows retries recovering." },
  { mode: "always_ok", label: "Always succeed", help: "Every request gets 200." },
  { mode: "always_fail", label: "Always fail", help: "Every request gets the status you choose. Shows retries running out." },
  { mode: "flaky_percent", label: "Flaky (percent)", help: "Fails at random with the given probability; a seed makes it repeatable." },
  { mode: "slow", label: "Slow", help: "Waits before answering 200. Long delays trigger the endpoint's timeout." },
  { mode: "timeout", label: "Never answers", help: "Holds the request until the sender gives up." },
  { mode: "status_sequence", label: "Status sequence", help: "Answers the listed statuses in order, then repeats the last one." },
];

export interface ScenarioParams {
  status?: number;
  n?: number;
  percent?: number;
  seed?: number;
  delayMs?: number;
  holdMs?: number;
  statuses?: number[];
  retryAfterSeconds?: number;
}

export interface Scenario {
  id: string;
  name: string;
  mode: ScenarioMode;
  params: ScenarioParams;
  verifySignature: boolean;
  hookUrl: string;
  expected: string;
  receivedCount: number;
  createdAt: string;
  expiresAt: string;
  /** Only in the creation response. */
  signingSecret?: string;
}

export interface CreateScenarioRequest {
  name: string;
  mode: ScenarioMode;
  params?: ScenarioParams;
  verifySignature?: boolean;
  signingSecret?: string;
}

export interface ReceivedRequest {
  id: string;
  webhookId: string | null;
  receivedAt: string;
  sequence: number | null;
  signatureValid: boolean | null;
  outcome: string;
  expectedOutcome: string | null;
  respondedStatus: number | null;
  respondedAfterMs: number | null;
  bodyBytes: number;
}

export interface ScenarioSummary {
  expected: string;
  received: number;
  rejectedSignatures: number;
  counted: number;
  pending: number;
  actualOutcomes: Record<string, number>;
  expectedOutcomes: Record<string, number> | null;
  mismatched: number | null;
  matchesExpected: boolean | null;
  nextExpectedOutcome: string | null;
}

export interface ReceivedRequestsPage extends Page<ReceivedRequest> {
  summary: ScenarioSummary;
}

const base = "/v1/simulator/scenarios";

export async function listScenarios(cursor: string | null = null, signal?: AbortSignal) {
  const query = new URLSearchParams({ limit: "50" });
  if (cursor) query.set("cursor", cursor);
  return (await request<Page<Scenario>>(`${base}?${query.toString()}`, { signal })).data;
}

export async function getScenario(id: string, signal?: AbortSignal) {
  return (await request<Scenario>(`${base}/${encodeURIComponent(id)}`, { signal })).data;
}

export async function createScenario(body: CreateScenarioRequest) {
  return (await request<Scenario>(base, { method: "POST", body })).data;
}

export async function deleteScenario(id: string) {
  await request<void>(`${base}/${encodeURIComponent(id)}`, { method: "DELETE" });
}

export async function getReceivedRequests(id: string, signal?: AbortSignal) {
  return (await request<ReceivedRequestsPage>(`${base}/${encodeURIComponent(id)}/requests?limit=100`, { signal })).data;
}
