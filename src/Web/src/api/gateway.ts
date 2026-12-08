import { request } from "./client";
import { keyPrefix, type Session } from "./session";

/** POST /v1/sandbox (Gateway): a 24-hour tenant limited to the Failure Simulator, with a key holding every scope. */
export interface SandboxResponse {
  tenantId: string;
  expiresAt: string;
  apiKey: string;
  allowedDestinationBaseUrl: string;
  policy: { rateLimitPerSec: number; burst: number; dailyEventQuota: number; maxPayloadBytes: number };
}

export interface TenantPolicy {
  tenantId: string;
  tenantKind: "sandbox" | "standard";
  tenantExpiresAt: string | null;
  rateLimitPerSec: number;
  burst: number;
  dailyEventQuota: number;
  maxPayloadBytes: number;
  allowedDestinations: "simulator_only" | "any_public";
}

export async function createSandbox(): Promise<Session> {
  const { data } = await request<SandboxResponse>("/v1/sandbox", { method: "POST", tenant: false });
  return {
    apiKey: data.apiKey,
    prefix: keyPrefix(data.apiKey),
    kind: "sandbox",
    tenantId: data.tenantId,
    expiresAt: data.expiresAt,
    allowedDestinationBaseUrl: data.allowedDestinationBaseUrl,
  };
}

export async function getPolicy(signal?: AbortSignal) {
  return (await request<TenantPolicy>("/v1/policy", { signal })).data;
}
