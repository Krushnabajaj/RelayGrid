// Hands a just-created endpoint's signing secret from the create page to the detail page in memory only.
// Router state would persist it in session history; this way a reload or Back can never show it again.

const pending = new Map<string, string>();

export function handOffSecret(endpointId: string, secret: string): void {
  pending.set(endpointId, secret);
}

/** Reads without removing, so it is safe in a state initializer (React may call those twice in development). */
export function peekSecret(endpointId: string): string | null {
  return pending.get(endpointId) ?? null;
}

/** Call once the secret is on screen (after mount) so it can never be shown a second time. */
export function forgetSecret(endpointId: string): void {
  pending.delete(endpointId);
}
