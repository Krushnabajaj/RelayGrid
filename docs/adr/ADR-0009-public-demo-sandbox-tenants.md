# ADR-0009: Public demo uses ephemeral sandbox tenants limited to Simulator destinations

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
Visitors should be able to try RelayGrid without creating an account. A public service that sends HTTP requests to user-supplied URLs is an SSRF and abuse risk. Full user accounts (sign-up, password reset, teams) add a lot of work that does not show anything about webhook delivery.

## Options considered
1. **Ephemeral sandbox tenants.** "Start a sandbox" creates a tenant that expires after 24 h and an API key scoped to it. Destinations are limited to the Simulator; strict quotas; regular cleanup.
2. Email and password accounts (ASP.NET Core Identity): real authentication, but password storage, verification email (a mail provider) and abuse handling.
3. GitHub OAuth sign-in: no passwords, but needs an OAuth app and abuse limits, and forces visitors to sign in.
4. A read-only demo with pre-recorded data: safe, but not interactive, and at risk of looking fake.

## Decision
Option 1. Permanent accounts are not built.

## Consequences
* The dashboard keeps the sandbox's API key in `sessionStorage`, sent only to its own origin. The Gateway serves the dashboard and the API from one origin, so no cookies or CORS are involved. A shorter-lived browser session token was designed but is not built.
* Sandbox creation is limited per client address (5 an hour by default).
* Sandbox tenants get low limits: 2 requests a second, a burst of 20, 500 events a day, 64 KB payloads.
* Standard tenants may deliver to any public HTTPS destination that passes the SSRF guard.

## Verification
`SandboxTests`: a sandbox is created without an account and gets a tenant, key and expiry; it can only register Simulator destinations, while standard tenants are not limited; creation is limited per client address; expired sandboxes stop working and are purged with their keys and audit rows, while live sandboxes and standard tenants are left alone. Cross-tenant 404 tests cover isolation between sandboxes.
