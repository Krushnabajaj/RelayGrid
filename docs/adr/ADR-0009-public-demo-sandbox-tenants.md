# ADR-0009: Public demo uses ephemeral sandbox tenants limited to Simulator destinations

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
Recruiters and developers should try RelayGrid without creating an account. A public service that sends HTTP requests to user-supplied URLs is an SSRF and abuse risk. Full user accounts (sign-up, password reset, teams) add weeks of non-differentiating work.

## Options considered
1. **Ephemeral sandbox tenants.** "Try the demo" creates a tenant that expires after 24 h, plus a session token (8 h) and an API key scoped to it. Destinations limited to the Simulator; strict quotas; daily cleanup.
2. Email/password accounts (ASP.NET Core Identity): real auth, but password storage, verification email (needs a mail provider) and abuse handling.
3. GitHub OAuth sign-in: no passwords; requires an OAuth app; still needs abuse limits; forces visitors to sign in.
4. Read-only demo with pre-recorded data: safe, but not interactive, and risks looking fake.

## Decision (proposed)
Option 1 for the MVP. Owner sign-in (option 3) moves to the roadmap after the MVP.

## Consequences
* Sandbox session token held in browser `sessionStorage` (not a cookie) to avoid cross-site cookie problems between the Pages domain and the API domain. XSS would expose an ephemeral sandbox only; strict CSP mitigates. Revisit if same-origin proxying through Cloudflare is adopted.
* Per-IP creation limit for sandboxes (for example 5/hour) to bound abuse.
* Self-hosted/local mode allows public HTTPS destinations through the SSRF guard.

## Verification
Tests: sandbox cannot register a non-Simulator URL; sandbox expires and is purged; tenant A's sandbox cannot see tenant B's data; sandbox creation is rate-limited per IP.
