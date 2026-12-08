import { useEffect, useRef } from "react";
import { NavLink, Outlet, useLocation, Link } from "react-router";
import { useQuery } from "@tanstack/react-query";
import { Activity, Send } from "lucide-react";
import { getReadiness } from "../api/health";
import { queryKeys } from "../api/queryKeys";
import type { HealthStatus } from "../api/types";
import { NavLogo } from "../components/Logo";
import { Pill, type Tone } from "../components/StatusPill";
import { Connect } from "../components/Connect";
import { SessionMenu } from "../components/SessionMenu";
import { ThemeToggle } from "../components/ThemeToggle";
import { useSession } from "../lib/TenantContext";
import { moreItems, navGroups, tabItems } from "./navigation";

const healthTone: Record<HealthStatus, Tone> = {
  Healthy: "succeeded",
  Degraded: "retrying",
  Unhealthy: "failed",
  Unreachable: "failed",
};

function ServiceHealth() {
  const { data, isPending } = useQuery({
    queryKey: queryKeys.health,
    queryFn: ({ signal }) => getReadiness(signal),
    staleTime: 15_000,
    retry: false,
  });
  return (
    <div className="service-health" title="Gateway readiness (/health/ready)">
      <span className="label">Gateway</span>
      {isPending ? <Pill tone="neutral">Checking</Pill> : <Pill tone={healthTone[data ?? "Unreachable"]}>{data ?? "Unreachable"}</Pill>}
    </div>
  );
}

/** Pages that work without an API key: the rest show the Connect card until there is one. */
const openPaths = ["/app/settings", "/app/demo", "/app/more"];

export function AppShell() {
  const location = useLocation();
  const { session } = useSession();
  const connected = session !== null || openPaths.includes(location.pathname);
  const mainRef = useRef<HTMLElement>(null);
  const firstRender = useRef(true);

  // After client-side navigation, move focus to the new page's heading so screen readers announce it.
  useEffect(() => {
    if (firstRender.current) {
      firstRender.current = false;
      return;
    }
    const heading = mainRef.current?.querySelector<HTMLElement>("h1");
    if (heading) {
      heading.setAttribute("tabindex", "-1");
      heading.focus({ preventScroll: false });
    }
  }, [location.pathname]);

  return (
    <div className="app-shell">
      <a className="skip-link" href="#main">
        Skip to content
      </a>

      <aside className="rail" aria-label="Primary">
        <Link to="/" className="brand" aria-label="RelayGrid home">
          <NavLogo />
          <span className="brand-name">RelayGrid</span>
        </Link>
        <nav className="rail-nav" aria-label="Dashboard">
          {navGroups.map((group) => (
            <div key={group.title} className="rail-group">
              <p className="label rail-group-title">{group.title}</p>
              <ul>
                {group.items.map(({ to, label, icon: Icon, end }) => (
                  <li key={to}>
                    <NavLink to={to} end={end} className="rail-link">
                      <Icon size={16} strokeWidth={1.5} aria-hidden="true" />
                      <span>{label}</span>
                    </NavLink>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </nav>
        <div className="rail-footer">
          <ServiceHealth />
          <p className="caption muted">
            <Activity size={12} strokeWidth={1.5} aria-hidden="true" /> Local development build
          </p>
        </div>
      </aside>

      <div className="app-body">
        <header className="topbar">
          <Link to="/" className="brand topbar-brand" aria-label="RelayGrid home">
            <NavLogo />
            <span className="brand-name">RelayGrid</span>
          </Link>
          <div className="topbar-actions">
            <Link to="/app/events/send" className="btn btn-secondary btn-sm topbar-send" aria-label="Send test event">
              <Send size={14} strokeWidth={1.5} aria-hidden="true" />
              <span>Send test event</span>
            </Link>
            <SessionMenu />
            <ThemeToggle />
          </div>
        </header>

        <main id="main" ref={mainRef} className="app-main" tabIndex={-1}>
          {connected ? <Outlet /> : <Connect />}
        </main>
      </div>

      <nav className="tabbar" aria-label="Dashboard">
        {tabItems.map(({ to, label, icon: Icon, end }) => (
          <NavLink
            key={to}
            to={to}
            end={end}
            // "More" stays highlighted on the screens it leads to.
            className={({ isActive }) =>
              `tabbar-link${isActive || (to === "/app/more" && moreItems.some((m) => location.pathname.startsWith(m.to))) ? " active" : ""}`
            }
          >
            <Icon size={20} strokeWidth={1.5} aria-hidden="true" />
            <span>{label}</span>
          </NavLink>
        ))}
      </nav>
    </div>
  );
}
