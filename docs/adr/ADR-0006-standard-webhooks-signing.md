# ADR-0006: Sign outbound webhooks using the Standard Webhooks specification

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Receivers must be able to verify that a webhook came from RelayGrid and was not replayed. A custom scheme would force every receiver to write custom verification code.

## Options considered
1. Custom `X-RelayGrid-Signature` header (HMAC of body).
2. **Standard Webhooks** (`webhook-id`, `webhook-timestamp`, `webhook-signature: v1,<base64 HMAC-SHA256(id.timestamp.body)>`, `whsec_` secrets), which has published verification libraries in many languages.
3. Asymmetric signatures (Ed25519, `v1a`): no shared secret, but less familiar to receivers.

## Decision
Option 2 with symmetric `v1` signatures. Multiple signatures during secret rotation. Asymmetric `v1a` is a possible later addition.

## Consequences
* Signing secrets must be recoverable to sign, so they are encrypted at rest, not hashed (unlike API keys).
* The Simulator verifies signatures with the same rules, which demonstrates rejection of invalid or stale signatures.
* Documentation includes verification examples in C# and Node.

## Verification
Unit tests against the specification's published test vectors; Simulator rejects tampered body, wrong secret, and timestamp older than 5 minutes.
