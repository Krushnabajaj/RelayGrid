// Who the dashboard calls the API as: an API key issued by the Gateway (ADR-0008). A sandbox key comes from
// POST /v1/sandbox; any other key can be pasted in. The key lives in sessionStorage (this tab only, cleared when
// the tab closes), never in localStorage, and is sent only to this origin as `Authorization: Bearer`.

const STORAGE_KEY = "relaygrid.session";

export interface Session {
  apiKey: string;
  /** Non-secret key prefix (`rg_` + 12 chars): shown in the UI and used to scope cached data. */
  prefix: string;
  kind: "sandbox" | "key";
  tenantId?: string;
  expiresAt?: string;
  /** Sandboxes may only deliver to the Failure Simulator; this is its base URL. */
  allowedDestinationBaseUrl?: string;
}

const API_KEY = /^rg_[a-z2-7]{12}_[A-Za-z0-9_-]{43}$/;

export function isValidApiKey(value: string): boolean {
  return API_KEY.test(value.trim());
}

export function keyPrefix(apiKey: string): string {
  return apiKey.trim().slice(0, 15);
}

export function getSession(): Session | null {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<Session>;
    if (typeof parsed.apiKey !== "string" || !isValidApiKey(parsed.apiKey)) return null;
    if (parsed.expiresAt && Date.parse(parsed.expiresAt) <= Date.now()) return null;
    return { ...parsed, apiKey: parsed.apiKey, prefix: keyPrefix(parsed.apiKey), kind: parsed.kind === "sandbox" ? "sandbox" : "key" };
  } catch {
    return null;
  }
}

export function saveSession(session: Session): void {
  try {
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify(session));
  } catch {
    // Storage blocked (private mode): the session lasts until reload.
  }
}

export function clearSession(): void {
  try {
    sessionStorage.removeItem(STORAGE_KEY);
  } catch {
    // Nothing stored.
  }
}

/** A session from a pasted key; throws with a readable message when the format is wrong. */
export function sessionFromKey(value: string): Session {
  const apiKey = value.trim();
  if (!isValidApiKey(apiKey)) {
    throw new Error("That doesn't look like a RelayGrid API key. Keys start with rg_ and are 59 characters long.");
  }
  return { apiKey, prefix: keyPrefix(apiKey), kind: "key" };
}
