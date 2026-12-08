# ADR-0006: Sign outbound webhooks using the Standard Webhooks specification

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Receivers must be able to verify that a webhook came from RelayGrid and was not replayed. A custom scheme would force every receiver to write custom verification code.

## Options considered
1. A custom `X-RelayGrid-Signature` header (HMAC of the body).
2. **Standard Webhooks** (`webhook-id`, `webhook-timestamp`, `webhook-signature: v1,<base64 HMAC-SHA256(id.timestamp.body)>`, `whsec_` secrets), which has published verification libraries in many languages.
3. Asymmetric signatures (Ed25519, `v1a`): no shared secret, but less familiar to receivers.

## Decision
Option 2 with symmetric `v1` signatures. During secret rotation, both the new and the previous secret sign each request. Asymmetric `v1a` signatures are a possible later addition.

## Consequences
* Signing secrets must be recoverable to sign, so they are encrypted at rest (AES-256-GCM), not hashed like API keys.
* The Simulator verifies signatures with the same rules, which shows invalid or stale signatures being rejected.

## Verification
`StandardWebhooksTests` matches the specification's published test vector and rejects a tampered body, wrong id, wrong secret and stale timestamp. `HookSignatureTests` shows the Simulator answering 401 to tampered, unsigned, stale and wrong-key requests and accepting rotation headers. An end-to-end test has the real Simulator verify every signed retry.
