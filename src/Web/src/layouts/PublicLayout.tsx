import { Link, NavLink, Outlet } from "react-router";
import { NavLogo } from "../components/Logo";
import { ThemeToggle } from "../components/ThemeToggle";

export function PublicLayout() {
  return (
    <div className="site">
      <a className="skip-link" href="#main">
        Skip to content
      </a>
      <header className="site-header">
        <div className="site-header-inner">
          <Link to="/" className="brand" aria-label="RelayGrid home">
            <NavLogo />
            <span className="brand-name">RelayGrid</span>
          </Link>
          <nav className="site-nav" aria-label="Site">
            <NavLink to="/architecture" className="nav-text optional-nav">
              Architecture
            </NavLink>
            <ThemeToggle />
            <Link to="/app" className="btn btn-secondary btn-sm">
              Dashboard
            </Link>
          </nav>
        </div>
      </header>
      <main id="main" className="site-main" tabIndex={-1}>
        <Outlet />
      </main>
      <footer className="site-footer">
        <div className="site-footer-inner">
          <div className="stack-sm">
            <p>
              <strong className="strong">RelayGrid</strong> · a portfolio project
            </p>
            <p>Runs on your machine. Not deployed, no analytics, no third-party requests.</p>
          </div>
          <ul aria-label="Footer">
            <li>
              <Link to="/architecture">Architecture</Link>
            </li>
            <li>
              <Link to="/app">Dashboard</Link>
            </li>
            <li>
              <Link to="/#getting-started">Getting started</Link>
            </li>
          </ul>
          <p className="caption">Licence not chosen yet.</p>
        </div>
      </footer>
    </div>
  );
}
