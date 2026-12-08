# ADR-0008: API key format `rg_<prefix>_<secret>`, SHA-256 hashed at rest

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
API keys authenticate every programmatic request. They must not be recoverable from a database leak, and lookup must be fast.

## Options considered
1. Store plaintext: unacceptable.
2. bcrypt/Argon2 hash: designed for low-entropy passwords; adds roughly 10–100 ms per request and requires scanning or a separate lookup id.
3. **Random 256-bit secret, SHA-256 hash, public prefix for lookup**, constant-time compare.

## Decision
Option 3. Key shown once at creation. Rotation issues a new key and sets an expiry (default 24 h) on the old one.

## Rationale
With 256 bits of entropy, brute-forcing a SHA-256 hash is infeasible, so a slow hash adds latency without adding security. The prefix lets users identify keys in the UI and lets secret scanners match the `rg_` pattern.

## Consequences
* Key loss means rotation; there is no recovery.
* We should register the key pattern with GitHub secret scanning later (custom pattern for the repository).

## Verification
Unit tests for generation entropy/format and constant-time verification; integration test that the plaintext appears nowhere in the database or logs.
