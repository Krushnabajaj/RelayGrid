# Worklog: web dashboard and landing page (`src/Web`)

**Date:** 2026-10-20 · **Branch:** `claude/web-dashboard-5f7ba5` · **Scope:** frontend only, no backend code changed.
For the main session to fold into CHANGELOG, TASK_BOARD (RG-060 / RG-070 partially), IMPLEMENTATION_STATUS,
TEST_RESULTS and SESSION_HANDOFF. Those shared files were not edited here.

## What was built

A static React app in `src/Web`, Switchboard design (provisional), that uses only the real Webhook Service API.

| Route | Screen | Backed by |
|---|---|---|
| `/` | Landing: hero with the owner's logo, headline, CTAs ("Try the demo" → `/app`, "Read the architecture" → `/architecture`), problem/approach, the five modules with their **real** status, architecture diagram, engineering choices (no stats), getting started, footer | static |
| `/architecture` | Hand-built summary of ARCHITECTURE.md: system diagram (built vs planned), happy path, delivery states, retries, idempotency per boundary, consistency trade-offs, security | static |
| `/app` | Overview: endpoint count (enabled/total), events accepted (counted by paging, capped at 1,000 and labelled), `/health/ready`, five most recent events, and a text list of views that are **not** available yet with their milestone | `GET /v1/endpoints`, `GET /v1/events`, `/health/ready` |
| `/app/endpoints` | List with cursor paging (Newer / Older) | `GET /v1/endpoints?limit&cursor` |
| `/app/endpoints/new` | Create; server Problem Details `errors` are shown per field (url, description, timeoutMs, retryPolicy) | `POST /v1/endpoints` |
| `/app/endpoints/:id` | Details, edit (PATCH sends only changed fields; empty description clears it), enable/disable, subscriptions add/remove (409 shown on the field), delete with an inline confirmation step (focus moves to "Yes, delete") | `GET/PATCH/DELETE /v1/endpoints/{id}`, subscriptions routes |
| `/app/events` | List with exact type filter (`?type=` in the URL) and cursor paging; sample events get the "Sample data" badge | `GET /v1/events?eventType&limit&cursor` |
| `/app/events/:id` | Derived status pill, metadata, pretty JSON payload with copy button, deliveries table (state pill, attempts, last status code); honest note that deliveries stay pending until the worker exists | `GET /v1/events/{id}` |
| `/app/events/send` | Event type, JSON payload editor (validated client-side: must be an object), optional idempotency key with "Generate key"; shows status, `Idempotent-Replayed`, `Location`, body, and 400/409/413/503 Problem Details; keeps a log of the last five sends | `POST /v1/events` |
| `/app/settings` | Dev tenant id, theme (system/dark/light), connection info | localStorage |

Shell: left rail (≈208 px, grouped Deliver / Configure, active item = inset outline + orange icon), top bar with
"Send test event", tenant switcher and theme toggle; below 768 px a top bar plus bottom tab bar (Overview, Events,
Endpoints, Settings). Skip link, focus moves to the page heading after navigation, live regions for copy and save
confirmations, labelled forms with `aria-describedby` errors, tables turn into stacked cards under 640 px.

**Not in the navigation on purpose:** Deliveries, Jobs, Simulator, Observability, Policies (no backend yet). The
Overview names them with "Arrives in M1/M2/M4". `/app/deliveries` and similar return the not-found page. The
command palette (optional) was not built.

### Design system
* `src/styles/tokens.css` holds every DESIGN_SYSTEM §2–§4/§8 token: dark default, light via
  `prefers-color-scheme: light`, and `<html data-theme="light|dark">` to force either (theme toggle, saved in
  localStorage and applied before first paint by an inline script in `index.html`).
* Components and the other stylesheets use tokens only. `src/styles/tokens.test.ts` fails the build's tests if any
  `.ts/.tsx/.css` file outside tokens.css contains a hex/rgb/hsl colour, a literal font family or a literal radius
  (checked by mutation: adding `color:#fff` to layout.css made it fail).
* Fonts: `@fontsource-variable/archivo` (`wdth.css`, so `font-stretch: 115%` works) and
  `@fontsource-variable/jetbrains-mono`, bundled into `dist/assets`.
* Logo: copied unmodified from `docs/assets/brand/` into `public/` (favicon.ico, icon-16/32/192/512, apple-touch-icon,
  social-preview) and `public/brand/` (h32/h64/h96 for the nav with 1x/2x/3x srcset; 480/800/1200/1600 w WebP +
  PNG for the hero `<picture>`), with width/height set and `alt="RelayGrid"` on the hero.

### API client (`src/api/`)
`request()` adds `X-RelayGrid-Dev-Tenant`, parses JSON / Problem Details into `ApiError` (status, problem,
`fieldErrors`), maps a failed fetch or the dev proxy's empty 500 to an "unreachable" error that names
localhost:5101. Query keys start with the tenant id; switching tenant also drops cached data.

## Versions (exact pins, `package-lock.json` committed)

Node 20.16.0 / npm 10.8.2 (unchanged; nothing installed globally).
Runtime: react 19.3.1, react-dom 19.3.1, react-router 7.18.4, @tanstack/react-query 5.104.5, lucide-react 1.59.0,
@fontsource-variable/archivo 5.3.0, @fontsource-variable/jetbrains-mono 5.3.0.
Dev: vite 6.4.4, @vitejs/plugin-react 4.7.0, typescript 5.9.3, vitest 3.2.7, jsdom 26.1.0,
@testing-library/react 16.3.3, @testing-library/dom 10.4.2, @testing-library/user-event 14.6.8,
@testing-library/jest-dom 6.9.1, @types/react 19.3.0, @types/react-dom 19.3.0.
Justifications are in `src/Web/README.md`. Version notes: react-router 8 needs Node ≥ 22.22; jest-dom 6.10.0 is
deprecated by its authors (needs Node 22), so 6.9.1. No ESLint (optional; not added to keep dependencies few).

## Commands

```bash
cd src/Web
npm ci
npm run build
npm test
npm run dev        # http://localhost:5180, proxies /v1 and /health to :5101
```

Port 5180 (not Vite's default 5173) because 5173 was already taken on this machine.

## Test results (2026-10-20)

* `npm ci && npm run build && npm test`: **exit 0** (169 packages installed; `tsc -b` clean; `vite build` 9 s, JS 402 kB / 122 kB gzip, CSS 32 kB; **50/50 tests pass** in 6 files). One earlier run of the chain failed on a type error in `tokens.test.ts` (a bad type predicate); fixed before the passing run.
* 50 tests in 6 files (Vitest 3.2.7 + jsdom):
  * `api/client.test.ts` (13): tenant header, Problem Details → field errors, detail as message, unreachable
    (fetch failure and empty proxy 500), 204, Idempotency-Key sent/omitted and replay header read, endpoint
    counting across pages and the page cap, tenant UUID validation and corrupted storage.
  * `pages/app/Endpoints.test.tsx` (12): server URL error shown on the URL field with `aria-invalid` and accessible
    description; required URL blocks the request; create payload; empty state; cursor paging; unreachable error
    state; delete needs confirmation (and focus moves to the confirm button); cancel; disable PATCH; edit sends only
    changed fields; duplicate subscription 409 and removal; 404 page.
  * `pages/app/Events.test.tsx` (8): payload parsing; invalid JSON blocked; 202 → replayed 202 → 409 sequence with
    the same key; validation errors mapped to fields; type filter goes to the API; sample-data badge; event detail
    (derived status, pretty payload, copy, deliveries); event with no deliveries.
  * `pages/app/Overview.test.tsx` (3): real counts, empty states, single unreachable error.
  * `App.test.tsx` (8): landing hero/CTAs/five modules and no pricing/testimonial/uptime text; architecture page;
    unbuilt screens absent from the rail; active rail item; tenant switcher validates, persists and is sent on later
    requests; Escape closes it and returns focus; theme cycle; not-found route.
  * `styles/tokens.test.ts` (6): token guard (above), all 15 colour tokens defined for dark + both light paths,
    format helpers, JSON highlighting.
* One failure found and fixed while writing tests: the CSS `?raw` imports came back empty under Vitest's default
  `css` handling, which made the token guard pass vacuously. Fixed with `test.css.include` for `src/styles/*.css`
  (the include regex must not end in `$`, because the module id carries `?raw`), then confirmed by mutation.

## Manual verification against the running Webhook Service

Compose was already up (postgres, rabbitmq, redis healthy). From this worktree, with the main checkout's `.env`
loaded: `dotnet run … -- migrate` applied one pending migration to the local Compose database,
`20261019190338_AddInboxAndOutboxTracing` (from RG-012, already on main), then the service ran on :5101
(`/health/ready` = Healthy, connected to RabbitMQ). Checked in the desktop app's built-in browser:

1. Landing (desktop, then 375 px light): hero, CTAs and logo render; only `localhost:5180` appears in the
   resource timing list; the loaded font faces are "Archivo Variable" and "JetBrains Mono Variable".
2. Overview with the default tenant: Endpoints 1 (1 enabled), Events accepted 0, readiness Healthy, empty recent
   events state.
3. New endpoint with `https://169.254.169.254/latest/meta-data`: the service's 400 Problem Details showed
   "This address is private or reserved. Use a public https URL." under the URL field. A public URL then created
   the endpoint and opened its detail page with a "created" notice.
4. Subscribed it to `invoice.paid`; adding `invoice.paid` again showed the service's 409 ("already subscribed")
   on the field.
5. Send test event with key `demo-order-1001`: 202 with 1 delivery; second send → "202 Accepted (replayed)" with
   `Idempotent-Replayed: true`; changed payload under the same key → 409 "Idempotency key already used" with the
   Problem Details body; the session log listed all three.
6. Events list → event detail: status "In progress" (derived), payload, one pending delivery linked to the
   endpoint, and the "accepted is not delivered" note.
7. 375 × 812 emulation: every route (`/`, `/architecture`, `/app`, endpoints list/new/detail, events
   list/detail/send, settings, an unknown route) had `scrollWidth` = 375, so no horizontal overflow. Bottom tab bar
   visible; tables stacked into cards.
8. Light theme via the toggle on the event detail page at 375 px; dark is the default elsewhere.
9. Deleted the test endpoint using the keyboard (focus lands on "Yes, delete", Enter): returned to the list with a
   "Deleted …" notice; focus moved to the page heading.
10. Stopped the Webhook Service: the Overview showed "Can't reach the Webhook Service" with the start instruction
    and a retry button.

Screenshots were taken in the browser pane during these steps (not saved to the repository): landing hero (dark,
desktop), overview with real counts, the URL validation error, the endpoint detail after creation, the
subscription 409, the replayed 202, the 409 with Problem Details, the events list, the event detail on mobile in
dark and light, the landing page on mobile in light, the delete confirmation, the post-delete list, and the
unreachable overview.

Test data left in the local Compose database (dev tenant `0199f6a0-0000-7000-8000-000000000001`): one event
`invoice.paid` (`demo-order-1001`) with one pending delivery, and the soft-deleted endpoint
`https://receiver.example.com/hooks`.

## Known gaps

* No command palette (optional in the brief).
* No ESLint; `npm run typecheck` (strict TypeScript) and the tests are the static checks.
* No axe-core or Playwright run (Playwright browsers were not to be installed). Accessibility is covered by
  role/label-based tests and manual keyboard checks only. Contrast relies on DESIGN_SYSTEM's measured tokens.
* Counts on the Overview are computed by paging the list APIs (up to 10 pages of 100) because there is no count
  endpoint; above 1,000 the tile says "1,000+".
* Deleted endpoints cannot be listed or restored from the UI (the API hides them).
* Delivery ids are shown but there is no delivery page: no API for it yet.
* The production build is plain static files; serving it with the API on one origin depends on the Gateway (M2).
  `npm run preview` proxies like the dev server.
* The landing page's module statuses and the Overview's milestone list are hard-coded from IMPLEMENTATION_STATUS /
  TASK_BOARD and must be updated with them.
* Node 20.16 is end-of-life; the toolchain choices (Vite 6, react-router 7, jest-dom 6.9.1) should be revisited
  after the planned Node 24 upgrade (RG-004).

## API needs for the backend

1. **Deliveries list**: `GET /v1/deliveries?state=&endpointId=&eventId=&cursor=` (newest first) for the Deliveries
   screen and per-endpoint delivery history.
2. **Delivery detail with attempts**: `GET /v1/deliveries/{id}` including the attempt timeline (number, started/
   finished, status code, outcome, duration, error, next retry time).
3. **Counts / summary**: e.g. `GET /v1/stats` or `?includeTotal=true` on lists (endpoints total/enabled, events in a
   window, deliveries by state) so the Overview does not page through lists.
4. **Event list filters**: status (derived) and time range (`acceptedAfter`/`acceptedBefore`); a list item could
   carry the derived status and delivery count so the list can show a status pill without N detail calls.
5. **Replay / cancel**: `POST /v1/deliveries/{id}/replay` and `/cancel` (planned M3) for the dead-letter
   affordance the design requires.
6. **Event types in use**: `GET /v1/event-types` (or distinct subscription types) to offer suggestions in the
   filter and subscription inputs.
7. **Endpoint secret / signing info** once Standard Webhooks signing lands (show/rotate secret).
8. **CORS or same-origin hosting decision** for production: with the Gateway serving both, nothing is needed.

Items 1, 2, 3 (as `/v1/stats/overview`), 5 and 7 were delivered on main (e5b3a3d, e984e93, 06a4155) and are used by
round 2 below. Still open: 4, 6, 8, and the follow-ups listed at the end of round 2.

---

# Round 2 (2026-10-20): deliveries, jobs, observability, signing secrets

Merged `main` into this branch locally (merge commit `33c8468`, clean, nothing pushed) to pick up the Webhook Service
deliveries/stats/secret APIs and the Job Service. No backend code was changed.

## What was added

| Route | Screen | Backed by |
|---|---|---|
| `/app` | Overview rebuilt on real stats: window selector (1h / 24h / 7d, kept in `?window=`), events accepted, delivery success and first-attempt success (**"No data" when null, never 0 %**), attempt latency p95, deliveries created per state (each links to the filtered list), top failing endpoints, Job Service queue backlog, recent events. If the Webhook Service is unreachable it shows one error, not four; if only the Job Service is down, just the queue card says so. | `GET /v1/stats/overview`, `GET /v1/stats/queue`, events, endpoints |
| `/app/deliveries` | List with state chips (multi-select, comma-joined `state=`), endpoint id and event id filters, all kept in the URL; cursor paging; server validation messages shown on the fields | `GET /v1/deliveries` |
| `/app/deliveries/:id` | Summary plus the **attempt timeline** (DESIGN_SYSTEM §5): mono timestamp, attempt number, outcome pill with an icon per outcome, HTTP status, duration, error kind and message, response snippet (collapsed), superseded marker, trace id with copy, attempts grouped by replay generation, the scheduled next attempt drawn dashed. Re-reads every 3 s while pending/retrying and stops when final; new attempts fade in once (off under reduced motion). **Replay** (failed or dead-lettered) and **Cancel** (pending or retrying, with a confirmation step); 409 Problem Details are shown with their title and detail. | `GET /v1/deliveries/{id}`, `POST …:replay`, `POST …:cancel` |
| `/app/jobs` | Queue tiles (due now, waiting for retry, running, oldest due wait, succeeded / failed / dead-lettered in 24 h), workers table (health from heartbeats; labelled "shared by all tenants"), job list with state filter and `before` paging | Job Service `GET /v1/stats/queue`, `/v1/workers`, `/v1/jobs` |
| `/app/jobs/:id` | Job summary (attempts of max, lease owner and expiry, fencing token, cancellation requested), executions table with superseded rows | `GET /v1/jobs/{id}` |
| `/app/observability` | Attempt totals by outcome class, success rates, **attempts-per-bucket chart**, latency p50/p95/p99, top failing endpoints; empty state when there were no attempts | `GET /v1/stats/overview` |
| `/app/endpoints/new` → detail | The `signingSecret` returned on create is shown **once** on the detail page with a copy button and "I have stored it". It is handed over in memory only (not router state), so Back or reload can never show it again. | `POST /v1/endpoints` |
| `/app/endpoints/:id` | "Deliveries" button (→ list filtered by endpoint); **Rotate secret** with a confirmation step, then the new secret once, noting the 24 h overlap | `POST /v1/endpoints/{id}/secret:rotate` |
| `/app/events/:id` | Delivery ids link to the delivery page; re-reads every 3 s while any delivery is in flight; the "worker is still being built" note is gone | — |
| `/app/more` | Mobile "More" tab listing Endpoints, Jobs, Observability, Settings; the More tab stays highlighted on those screens | — |

Navigation: Deliver (Overview, Events, Endpoints, Deliveries) · Operate (Jobs, Observability) · Configure (Settings).
Mobile tab bar: Overview, Deliveries, Events, More (DESIGN_SYSTEM §6 lists Simulator in that slot; it is not merged).
Still not in the navigation: Simulator (on another branch) and Policies (M2). The Overview names them as text.

Vite proxy: `/v1/jobs`, `/v1/workers`, `/v1/stats/queue` → `localhost:5102`, placed before the general `/v1` →
`localhost:5101` entry (Vite uses the first match).

### The chart (dataviz method applied)
* Form: stacked columns, attempts per time bucket (5 min / 1 h / 6 h). Empty buckets are filled with zeros so the
  time axis is honest. Whole-number axis maxima (e.g. 23 → 30, so the mid tick is 15, not 12.5).
* Colour: the two status tokens. Validated with the dataviz palette script (run from a scratch copy because the
  script is ESM): normal-vision separation passes (ΔE 32.4 dark, 27.7 light), but deutan separation is in the 6–8 band
  (6.1 dark, 6.7 light), which is legal only with secondary encoding. So "not succeeded" segments also carry a
  135° hatch, sit on top with a 2 px gap, and there is a legend, a per-column `aria-label`, a hover/focus tooltip and
  a "Show as table" view. (The dark pair also "fails" the categorical lightness band; it is a status pair, not a
  categorical palette, so that check does not apply.) Bars are capped at 24 px with a rounded top only.
* Plain HTML/CSS, no chart library, colours from tokens (checked by computed style in both themes).

## Test results (round 2)

`npm ci && npm run build && npm test`: **exit 0**. 169 packages; `tsc -b` clean; build JS 447 kB (132 kB gzip), CSS
41 kB. **71/71 tests pass** in 8 files (was 50/6). New:
* `Deliveries.test.tsx` (8): state chips → `state=failed%2Cdead_lettered`; endpoint filter from the URL with the
  server's 400 message on the field; empty filter result; timeline outcomes/HTTP status/superseded/snippet/trace id;
  replay → generation 1 and the button disappears; replay 409 shown with title and detail; cancel needs confirmation
  (focus on "Yes, cancel"), scheduled retry drawn, live-refresh note; 404.
* `Operate.test.tsx` (10): Jobs queue/workers/jobs, `before` paging and state filter; wait formatting; job detail
  with lease, fencing token and superseded execution; Observability chart (12 buckets for 1 h, legend, table view,
  aria-labels), empty state, bucket filling and axis maxima; signing secret shown once after create and never on a
  fresh load; rotate after confirmation; endpoint → deliveries link.
* `Overview.test.tsx` rewritten (6): real figures, "No data" instead of 0 %, window switch requests `?window=7d`,
  no-endpoints empty state, one error when the Webhook Service is down, partial failure when only the Job Service is
  down.
* `App.test.tsx`: nav now includes Deliveries, Jobs and Observability and still excludes Simulator and Policies;
  "More" stays active on its screens; `/app/simulator` is not found.

Failures on the way: four existing tests failed after the nav/Overview change, as expected (rewritten); one new test
used an ambiguous text query (fixed); the first `npm ci` failed with `EPERM` on `esbuild.exe` because the dev server
was still running (stopped it, re-ran, passed).

## Manual verification (round 2, built-in browser)

Stack started with `bash scripts/development/start-local.sh` from this worktree (a copy of the main checkout's `.env`,
git-ignored). Both services reported `ready=Healthy`; the script applied pending migrations to the shared Compose
database as it does for everyone.

1. Created `http://localhost:5102/health/live` (demo-fast) in the UI: the detail page showed "Signing secret: shown
   once" with the `whsec_…` value and a copy button.
2. Through the API: subscribed it to `*`; added `http://localhost:5102/does-not-exist` and `http://localhost:5199/hook`
   (both demo-fast, 2 s timeout) subscribed to `order.created`; sent 3 `invoice.paid` and 2 `order.created` events.
   After 8 s: 5 succeeded, 3 failed (404 is non-retryable), 2 retrying.
3. Opened a retrying delivery: the timeline showed attempts 1–4 as Retryable with "timeout: No response within 2000
   ms" and "Attempt 5 scheduled" dashed; live refresh then flipped it to **Dead-lettered** and the Replay button
   appeared without a reload.
4. Replay: notice "pending again under replay generation 1"; the timeline grouped "Original delivery" and "Replay 1"
   and kept updating. My Cancel attempt came too late (demo-fast exhausted the retries first); the cancel option then
   correctly disappeared. Cancel is covered by the unit test instead.
5. Overview (1 h): events 6, delivery success 50 %, first-attempt 50 %, p95 2,012.8 ms (23 attempts), states 5 / 3 / 2,
   top failing endpoints `:5199` (15) `/does-not-exist` (2, last 404) and the old deleted endpoint (1), queue all zero.
6. Jobs: queue tiles, two workers (one healthy, one stale from an earlier process, shown as "No heartbeat"), eleven
   jobs incl. two dead-lettered jobs for the replayed delivery.
7. Observability (1 h): 23 attempts, 15 retryable, 3 non-retryable; chart columns with the hatched segment; keyboard
   focus on a column shows its tooltip ("01:10 · 1 attempt · 0 succeeded · 1 not · p95 0 ms").
8. 375 px sweep over `/app`, deliveries list (with and without filters), delivery detail, jobs, job detail,
   observability, more, endpoint detail, events: no page overflow on any. The chart's table view was made to stack
   like the other tables.
9. Theme check by computed style on the chart: dark `#3CCB7F` / `#F0616D`, light `#0C7140` / `#BC2A38`. Timeline
   screenshot taken in dark at 1100 × 800.

Screenshots: endpoint detail with the one-time secret; dead-lettered delivery with Replay; observability KPIs and the
chart; the attempt timeline (dark). The browser pane was hidden for part of this round, so some screenshots came back
cropped; those checks were done through the DOM instead (page text, computed styles, bounding boxes).

Found and fixed during verification: the top-bar "Send test event" link had no accessible name under 768 px (its
text is hidden there), now `aria-label`led; "1 attempts" pluralisation; the 12.5 axis tick.

Local data left for the default dev tenant: three endpoints (`:5102/health/live`, `:5102/does-not-exist`,
`:5199/hook`), five events and their deliveries/jobs. Afterwards I stopped both services with
`stop-local.sh` (ports 5101/5102 free again); Compose infrastructure was left running as it was.

Process note: one `npx prettier --version` check downloaded Prettier into the npm cache (not into the project,
nothing committed, not used). I avoided it afterwards.

## Known gaps (round 2)

* Simulator and Policies screens: their services are not on main yet.
* No trace viewer: attempts show the trace id (copyable) but there is nothing to link to until M4.
* Delivery and job lists don't auto-refresh (detail pages do while in flight); the queue tile refreshes every 10 s
  and workers every 15 s.
* The event list still has no derived status column (needs status in the list API, item 4 above).
* The Observability chart has one measure (attempt counts); per-bucket p95 is in the tooltip and table only, by
  design (no dual axis).

## API follow-ups for the backend

1. Event list: derived status and delivery count per item; `status` and time-range filters.
2. Deliveries list: `eventType` filter and time range (`createdAfter`), so the Overview state counts can link to an
   exactly matching list (today the link shows all-time deliveries in that state, not just the window).
3. A count or `total` on list endpoints (endpoints especially) to avoid paging to count.
4. Job Service health through the proxy (e.g. `/health/jobs` or readiness in `/v1/workers`) so the rail can show both
   services' readiness.
5. Trace links once OpenTelemetry lands (a trace URL template in config).
