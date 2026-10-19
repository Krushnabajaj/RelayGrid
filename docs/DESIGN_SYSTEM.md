# RelayGrid Design System: Switchboard

> **Status: Accepted, provisional (owner decision 2026-10-19).** The owner chose direction A, *Switchboard*, "for now" and may change it later. To keep that change cheap, **components must never use literal colours, fonts or radii**. Everything goes through the tokens below, which will live in a single `src/Web/src/styles/tokens.css`. Switching direction should mean replacing that file plus the logo assets, not touching components.
>
> The original proposals for all three directions remain in [design/design-directions.html](design/design-directions.html).

## 1. Personality

An instrument panel for event delivery: a control room at night. Dense but calm, keyboard-first, monospaced wherever data lives. **Orange marks the live signal path and the single primary action. Nothing else is orange.**

Do: hairline structure, tabular numbers, precise timestamps, restrained motion.
Don't: gradients as decoration, glassmorphism, neon glows, emoji, orange used for warnings, more than one primary button per view.

## 2. Colour tokens

Dark is the default theme. Light is fully supported and follows the system setting unless the user overrides it.

| Token | Role | Dark | Light |
|---|---|---|---|
| `--bg` | Page background | `#0C0D10` | `#F4F5F7` |
| `--surface` | Cards, panels, nav | `#15171C` | `#FFFFFF` |
| `--surface-2` | Raised / hover / secondary button | `#1D2027` | `#ECEEF2` |
| `--border` | Hairline dividers (decorative) | `#2A2E37` | `#D7DBE2` |
| `--border-strong` | Form-control outlines, focus-adjacent boundaries (≥ 3:1) | `#646B78` | `#7F8693` |
| `--text` | Primary text | `#ECEDEF` | `#121419` |
| `--muted` | Secondary text, labels | `#949AA6` | `#5A6170` |
| `--primary` | Signal accent, primary action, active nav icon | `#FF8F3F` | `#B04A0A` |
| `--on-primary` | Text on primary | `#1C0F04` | `#FFFFFF` |
| `--secondary` | Links, info accents | `#8FB3D9` | `#2A649B` |
| `--status-succeeded` | Succeeded | `#3CCB7F` | `#0C7140` |
| `--status-retrying` | Retrying, warnings | `#F2C94C` | `#836100` |
| `--status-failed` | Failed, dead-lettered, destructive | `#F0616D` | `#BC2A38` |
| `--status-pending` | Pending, info | `#8FB3D9` | `#2A649B` |
| `--status-neutral` | Cancelled, disabled | `#8A909B` | `#5F6673` |

Changed from the proposal after measurement: light `--primary` (`#B84F0C` → `#B04A0A`), light success, retrying, failed, pending and neutral, and dark neutral were darkened or lightened to pass AA. `--border-strong` was added.

### Measured contrast (WCAG 2.x formula, computed 2026-10-19)

| Pair | Dark | Light | Target |
|---|---|---|---|
| text / bg | 16.59 | 16.89 | 4.5 |
| muted / surface | 6.35 | 6.22 | 4.5 |
| primary / bg | 8.56 | 5.03 | 4.5 (used as text and fill) |
| on-primary / primary | 8.27 | ≈ 5.5 | 4.5 |
| status text on its 14 % tinted pill (lowest of the five) | 4.60 (neutral) | 4.71 (retrying) | 4.5 |
| border-strong / surface | 3.34 | 3.66 | 3.0 (non-text) |

Measured with a script, not an accessibility audit. A real axe-core and manual check is part of M5.

### Status rules

* Every state has **colour, a label and a shape** (the pill's square dot, and an icon in the timeline), so colour is never the only signal.
* Retrying is yellow (`#F2C94C`) and the brand is orange (`#FF8F3F`). Never use the brand colour to mean "warning".
* Failed and Dead-lettered share the red token but always show their label. Dead-lettered also shows a replay affordance.

## 3. Typography

| Role | Family | Settings | Use |
|---|---|---|---|
| Display | Archivo | `font-stretch: 115%`, weight 700, tracking −0.01em | Page titles, hero, KPI values |
| UI / body | Archivo | 100 %, weight 400–600 | Everything else |
| Data | JetBrains Mono | weight 400–500 | IDs, timestamps, status codes, payloads, durations |

Fallbacks: `'Archivo', system-ui, sans-serif` and `'JetBrains Mono', ui-monospace, Consolas, monospace`. Both fonts are OFL-licensed; they will be **self-hosted** in the web app (no Google Fonts request at runtime) for privacy and offline development.

Type scale (px / line height): 12/16 caption · 13/20 table and UI · 15/24 body · 18/26 section · 22/28 page title · 32/36 display · 44/48 hero.
Labels: 10.5 px uppercase, tracking 0.08em, `--muted`.
Use `font-variant-numeric: tabular-nums` everywhere numbers align.

## 4. Space, radius, elevation

* Spacing on a 4 px base: 4, 8, 12, 16, 20, 24, 32, 40, 56.
* Radius: 3 px pills, 5 px small controls, 6 px buttons and inputs, 8 px cards, 10 px dialogs.
* Elevation: on dark, depth comes from lighter surfaces (`--surface` → `--surface-2`), not shadows. On light, at most one soft shadow for overlays (`0 8px 24px rgb(18 20 25 / 0.12)`).

## 5. Components (first set, to be built in M5)

| Component | Notes |
|---|---|
| Button | `primary` (one per view), `secondary`, `ghost`, `danger` (outlined, opens a confirmation) |
| Status pill | Square dot, mono uppercase label, 14 % tinted background |
| Table | 13 px, hairline rows, sticky header, tinted selected row, cursor pagination ("Older →") |
| Attempt timeline | Vertical; mono timestamp, then the event and the reason; future attempts drawn dashed |
| KPI tile | Label, value in display face, a comparison line. Only for real data or labelled samples |
| Input | `--border-strong` outline, helper text, error text naming the fix |
| Copy button | On every ID and code sample; announces "Copied" through a live region |
| Sample-data badge | Dashed outline, mono uppercase "Sample data". **Mandatory** on any seeded or simulated figures |
| Command palette | ⌘K / Ctrl+K: jump to delivery, event or endpoint by id |

## 6. Navigation

Compact left rail (≈ 208 px) with an icon and label for each item, grouped:
**Deliver:** Overview, Events, Endpoints, Deliveries · **Operate:** Jobs, Simulator, Observability · **Configure:** Policies, Settings.
The active item uses an inset outline with an orange icon, not a coloured side bar. Below 768 px the rail becomes a bottom tab bar (Overview, Deliveries, Simulator, More).

Screens whose backend does not exist yet stay **out of the live navigation** rather than showing placeholders.

## 7. Icons

Outline icons, 1.5 px stroke, 16 px and 20 px on a 24 px grid. Library: Lucide (ISC licence), tree-shaken, one library only.

## 8. Motion

150–200 ms ease-out for hover and expand, 0 ms when `prefers-reduced-motion` is set. The only "signature" motion is a new attempt appearing in the timeline. No looping or ambient animation, and no fake live tickers.

## 9. Logo: Relay Path

A 3×3 grid of nodes. One step-shaped route lights up from the first node to the destination node.

| Asset | File | Use |
|---|---|---|
| Icon for dark backgrounds | [assets/brand/relaygrid-icon-dark.svg](assets/brand/relaygrid-icon-dark.svg) | App rail, dark README |
| Icon for light backgrounds | [assets/brand/relaygrid-icon-light.svg](assets/brand/relaygrid-icon-light.svg) | Light README, docs |
| Wordmark, dark | [assets/brand/relaygrid-wordmark-dark.svg](assets/brand/relaygrid-wordmark-dark.svg) | README header (dark mode) |
| Wordmark, light | [assets/brand/relaygrid-wordmark-light.svg](assets/brand/relaygrid-wordmark-light.svg) | README header (light mode) |
| Favicon (adapts to OS theme) | [assets/brand/favicon.svg](assets/brand/favicon.svg) | Web app |

Clear space: half the icon's height on every side. Minimum size: 16 px for the icon and 96 px wide for the wordmark.
**Known gap:** the wordmark SVGs use live text (Archivo, with fallbacks), so they render in a fallback font where Archivo isn't installed, GitHub included. Before the brand is frozen, outline the text to paths. That needs font tooling, which isn't set up yet, and is tracked as RG-009.

## 10. Accessibility commitments

WCAG 2.2 AA contrast (measured above). Visible 2 px focus ring in `--secondary`. Full keyboard operation including the command palette. Tap targets of at least 44 px on touch. Live regions for toasts and copy confirmations. No information conveyed by colour alone.
