# RelayGrid Web

The RelayGrid dashboard and public site: a static React app that talks only to the documented `/v1` API through the
Gateway. Design tokens and components are described in [docs/DESIGN_SYSTEM.md](../../docs/DESIGN_SYSTEM.md).

## Run it

In the full local stack you don't need to run anything here: `start-local.sh` builds this app and the Gateway serves
it at http://localhost:5100.

For frontend work with hot reload, start the stack first, then:

```bash
npm ci
```

```bash
npm run dev
```

Open http://localhost:5180. The dev server proxies `/v1` and `/health` to the Gateway on `http://localhost:5100`, so
the browser stays on one origin and nothing needs CORS.

| Script | What it does |
|---|---|
| `npm run build` | Type-check, then a production bundle in `dist/` |
| `npm test` | Vitest with jsdom |
| `npm run typecheck` | `tsc -b` only |
| `npm run preview` | Serves `dist/` on port 5181 with the same proxy |

Node.js 22.12 or newer is required.

## Signing in

The dashboard calls the API with a RelayGrid API key, sent as `Authorization: Bearer`. **Start a sandbox** creates a
24-hour tenant whose webhooks can only go to the built-in Failure Simulator; you can also paste a key created with
`POST /v1/api-keys`. The key is kept in `sessionStorage` (this tab only) and is never sent to another origin.

## Layout

| Path | What |
|---|---|
| `src/styles/tokens.css` | Every colour, font family, radius, spacing and motion value. A test fails if any other file uses a literal colour, font family or radius. |
| `src/styles/base.css`, `layout.css`, `dashboard.css` | Element styles and component classes, written against tokens only |
| `src/api/` | Typed API client (`client.ts`: fetch, Problem Details to `ApiError`), one module per resource, the session store and query keys. No React here. |
| `src/lib/` | Tenant context, formatting, theme, project links and small hooks |
| `src/components/` | Status pills, attempt timeline and chart, connect form, session menu, copy button, JSON view, pager, empty and error states |
| `src/layouts/` | `AppShell` (side rail, bottom tab bar under 768 px), `navigation.ts` (the one list of nav items), `PublicLayout` |
| `src/pages/` | Landing, Architecture, and `app/`: Overview, Events, Endpoints, Deliveries, Guided demo, Simulator, Jobs, Observability, Settings |
| `public/` | Favicons, the social preview image and the logo files from `docs/assets/brand/` |

The attempts chart is plain HTML and CSS, without a chart library.

## Dependencies

All versions are pinned exactly and the lockfile is committed.

| Package | Why |
|---|---|
| react, react-dom 19 | UI |
| react-router 7 | Routing for `/`, `/architecture` and `/app/*` |
| @tanstack/react-query 5 | Server-state caching, loading and error states, tenant-scoped cache keys |
| lucide-react | Outline icons, tree-shaken per icon |
| @fontsource-variable/archivo, jetbrains-mono | Self-hosted fonts, so there are no font requests to third parties |
| vite 6, @vitejs/plugin-react | Dev server and bundler |
| typescript 5.9 | Strict type checking before every build |
| vitest 4, jsdom, @testing-library/* | Component tests that query by role and label, the way a user or screen reader would |

Not added on purpose: a CSS framework, a chart or diagram library, and analytics of any kind.

## Privacy

The built app makes requests only to its own origin. Fonts and images are bundled, `.npmrc` turns off npm's funding,
audit and update-notifier calls, and there is no telemetry.
