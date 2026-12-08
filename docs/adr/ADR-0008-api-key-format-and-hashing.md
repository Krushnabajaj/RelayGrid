# ADR-0008: API key format `rg_<prefix>_<secret>`, SHA-256 hashed at rest

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
API keys authenticate every programmatic request. They must not be recoverable from a database leak, and lookup must be fast.

## Options considered
1. Store plaintext: unacceptable.
2. bcrypt or Argon2 hash: designed for low-entropy passwords; adds roughly 10 to 100 ms per request and needs a scan or a separate lookup id.
3. **A random 256-bit secret, a SHA-256 hash, and a public prefix for lookup**, with a constant-time compare.

## Decision
Option 3. The key is shown once at creation. Rotation issues a new key and sets an expiry (default 24 h) on the old one.

## Rationale
With 256 bits of entropy, brute-forcing a SHA-256 hash is infeasible, so a slow hash adds latency without adding security. The prefix lets users identify keys in the UI, and the `rg_` marker lets secret scanners match the pattern.

## Consequences
* A lost key means rotation; there is no recovery.
* The `rg_` pattern makes a custom secret-scanning rule straightforward; none is registered yet.

## Verification
`ApiKeyFormatTests` checks generation, format and parsing. `GatewayAuthTests` checks that the plaintext key never reaches the database or the logs, that invalid and revoked keys are refused, and that a rotated key works during the overlap and stops after it.
