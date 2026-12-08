# RelayGrid Web

The RelayGrid dashboard and public landing page: a static React app that talks only to the documented `/v1` API.
Design direction: **Switchboard** (provisional), see [docs/DESIGN_SYSTEM.md](../../docs/DESIGN_SYSTEM.md).

## Run it

Needs Node.js 20.16 or newer (Vite 6 is used because Vite 7+ needs Node 20.19). Start the services first
(`bash scripts/development/start-local.sh` from the repository root, see docs/DEPLOYMENT.md). The dev server proxies
`/v1/jobs`, `/v1/workers` and `/v1/stats/queue` to the Job Service on `http://localhost:5102`, and every other `/v1`
path plus `/health` to the Webhook Service on `http://localhost:5101`, so neither service needs CORS setup.

```bash
npm ci
```

```bash
npm run dev
```

Open http://localhost:5180. Other scripts: `npm run build` (type-check + production bundle in `dist/`),
`npm test` (Vitest, jsdom), `npm run typecheck`, `npm run preview` (serves `dist/` on 5181 with the same proxy).

The dev tenant UUID sent as `X-RelayGrid-Dev-Tenant` is chosen in the header (key icon) or under Settings and kept
in localStorage. The default, `0199f6a0-0000-7000-8000-000000000001`, matches the Scalar explorer and the demo tour.

## Layout

| Path | What |
|---|---|
| `src/styles/tokens.css` | **Every** colour, font family, radius, spacing and motion value. Swap this file (plus `public/brand/`) to change design direction. A test fails if any other file uses a literal colour, font family or radius. |
| `src/styles/base.css`, `layout.css`, `dashboard.css` | Element styles and component classes, written against tokens only |
| `src/api/` | Typed API client (`client.ts`: fetch, Problem Details → `ApiError`), resources (`endpoints.ts`, `events.ts`, `deliveries.ts`, `stats.ts`, `jobs.ts`, `health.ts`), dev tenant storage, query keys. No React here. |
| `src/components/` | Status pills, copy button, JSON view, form field, pager, states, attempt timeline, attempts chart, segmented control, one-time secret reveal, tenant switcher, theme toggle |
| `src/layouts/` | `AppShell` (left rail; bottom tab bar under 768 px), `navigation.ts` (the one list of nav items), `PublicLayout` |
| `src/pages/` | Landing, Architecture, and `app/` screens: Overview, Events (list/detail/send), Endpoints (list/new/detail), Deliveries (list/detail), Jobs (queue, workers, list, detail), Observability, Settings, More (mobile) |
| `public/` | Favicons and the logo files from `docs/assets/brand/`, unmodified (DESIGN_SYSTEM §9) |

Screens without a backend yet (Simulator, Policies) are deliberately not in the navigation; the Overview lists them
as text with the milestone they arrive in. The attempts chart is plain HTML/CSS (no chart library).

## Dependencies (all versions pinned exactly; lockfile committed)

Runtime:

| Package | Version | Why |
|---|---|---|
| react, react-dom | 19.3.1 | The planned frontend stack (React + TypeScript + Vite, see the root README) |
| react-router | 7.18.4 | Client-side routing for `/`, `/architecture` and `/app/*`. v8 needs Node 22, so v7 |
| @tanstack/react-query | 5.104.5 | Server-state caching, loading/error states, invalidation after mutations, tenant-scoped cache keys |
| lucide-react | 1.59.0 | The icon set named in DESIGN_SYSTEM §7 (outline, 1.5 px stroke); tree-shaken per icon |
| @fontsource-variable/archivo | 5.3.0 | Self-hosted Archivo with the width axis (display style uses `font-stretch: 115%`); no Google Fonts at runtime |
| @fontsource-variable/jetbrains-mono | 5.3.0 | Self-hosted data font |

Development:

| Package | Version | Why |
|---|---|---|
| vite | 6.4.4 | Dev server + bundler; the newest major that supports Node 20.16 |
| @vitejs/plugin-react | 4.7.0 | JSX/Fast Refresh for Vite 6 |
| typescript | 5.9.3 | Strict type checking (`tsc -b` runs before every build) |
| vitest | 3.2.7 | Test runner that shares Vite's config; the 3.x line targets Vite 6 and Node 20 |
| jsdom | 26.1.0 | DOM for component tests |
| @testing-library/react, /dom, /user-event | 16.3.3, 10.4.2, 14.6.8 | Tests that query by role and label, like a user or screen reader would |
| @testing-library/jest-dom | 6.9.1 | Accessible-name/description matchers. 6.10.0 is deprecated (needs Node 22) |
| @types/react, @types/react-dom | 19.3.0 | Types |

Not added on purpose: ESLint (type-checking plus tests cover this project for now), a CSS framework, a markdown or
diagram renderer (the architecture page is hand-built), Playwright (no browser downloads), analytics of any kind.

## Privacy

The built app makes requests only to its own origin. Fonts and images are bundled. `.npmrc` turns off npm's
funding, audit and update-notifier calls during installs. There is no telemetry.
