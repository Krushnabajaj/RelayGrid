import type { ProblemDetails } from "./types";
import { getSession } from "./session";

export const AUTHORIZATION_HEADER = "Authorization";
export const IDEMPOTENCY_HEADER = "Idempotency-Key";
export const REPLAYED_HEADER = "Idempotent-Replayed";

/**
 * An HTTP failure with the server's Problem Details (when it sent any). `status` is 0 when the
 * request never got an HTTP response (network down, service not running behind the dev proxy).
 */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails | null;
  /** From Retry-After on 429 and 503 responses. */
  readonly retryAfterSeconds: number | null;

  constructor(status: number, problem: ProblemDetails | null, message: string, retryAfterSeconds: number | null = null) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.problem = problem;
    this.retryAfterSeconds = retryAfterSeconds;
  }

  /** Field errors from a validation problem, keyed by the request property name the API reported. */
  get fieldErrors(): Record<string, string[]> {
    return this.problem?.errors ?? {};
  }

  get isUnreachable(): boolean {
    return this.status === 0 || this.status === 502 || this.status === 504;
  }

  /** The API key is missing, wrong, expired or revoked. */
  get isUnauthenticated(): boolean {
    return this.status === 401;
  }
}

export interface ApiResponse<T> {
  status: number;
  headers: Headers;
  data: T;
}

export interface RequestOptions {
  method?: "GET" | "POST" | "PATCH" | "DELETE";
  body?: unknown;
  headers?: Record<string, string>;
  signal?: AbortSignal;
  /** Send the session's API key (true for every /v1 call except creating a sandbox). */
  tenant?: boolean;
}

const UNREACHABLE_MESSAGE =
  "RelayGrid is not reachable. Start the local stack with bash scripts/development/start-local.sh (Gateway on http://localhost:5100) and try again.";

/** Low-level request: returns status, headers and parsed JSON body; throws ApiError for non-2xx. */
export async function request<T>(path: string, options: RequestOptions = {}): Promise<ApiResponse<T>> {
  const headers: Record<string, string> = { Accept: "application/json, application/problem+json", ...options.headers };
  const session = options.tenant !== false ? getSession() : null;
  if (session) {
    headers[AUTHORIZATION_HEADER] = `Bearer ${session.apiKey}`;
  }

  let body: string | undefined;
  if (options.body !== undefined) {
    headers["Content-Type"] = "application/json";
    body = JSON.stringify(options.body);
  }

  let response: Response;
  try {
    response = await fetch(path, { method: options.method ?? "GET", headers, body, signal: options.signal });
  } catch (error) {
    if (error instanceof DOMException && error.name === "AbortError") {
      throw error;
    }
    throw new ApiError(0, null, UNREACHABLE_MESSAGE);
  }

  const parsed = await readBody(response);

  if (!response.ok) {
    const problem = isProblem(parsed) ? parsed : null;
    // The Vite dev proxy answers an empty 500 when nothing listens on the target port.
    if (problem === null && response.status >= 500 && parsed === undefined && response.status !== 503) {
      throw new ApiError(502, null, UNREACHABLE_MESSAGE);
    }
    const retryAfter = Number.parseInt(response.headers.get("Retry-After") ?? "", 10);
    throw new ApiError(response.status, problem, describeProblem(response.status, problem), Number.isFinite(retryAfter) ? retryAfter : null);
  }

  return { status: response.status, headers: response.headers, data: parsed as T };
}

async function readBody(response: Response): Promise<unknown> {
  if (response.status === 204) {
    return undefined;
  }
  const text = await response.text();
  if (text.length === 0) {
    return undefined;
  }
  const type = response.headers.get("Content-Type") ?? "";
  if (type.includes("json")) {
    try {
      return JSON.parse(text) as unknown;
    } catch {
      return text;
    }
  }
  return text;
}

function isProblem(value: unknown): value is ProblemDetails {
  return typeof value === "object" && value !== null && ("title" in value || "status" in value || "errors" in value);
}

/** One human sentence for an error: the server's detail, else its title, else a status-based fallback. */
export function describeProblem(status: number, problem: ProblemDetails | null): string {
  if (problem?.detail) return problem.detail;
  if (problem?.errors && Object.keys(problem.errors).length > 0) {
    return "Some fields need attention. Check the messages next to them.";
  }
  if (problem?.title) return problem.title;
  switch (status) {
    case 400:
      return "The request was not valid.";
    case 401:
      return "Your API key is missing, expired or revoked. Start a new sandbox or paste a key in Settings.";
    case 403:
      return "Your API key doesn't have the scope this needs.";
    case 429:
      return "Too many requests for this tenant's rate limit. Wait a moment and try again.";
    case 404:
      return "Not found. It may have been deleted, or it belongs to another tenant.";
    case 409:
      return "That conflicts with existing data.";
    case 413:
      return "The request body is too large.";
    case 503:
      return "The service cannot store data right now (database unavailable). Try again shortly.";
    default:
      return `The request failed with HTTP ${status}.`;
  }
}

/** A message for any error thrown from a query or mutation. */
export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message;
  if (error instanceof Error) return error.message;
  return "Something went wrong.";
}
