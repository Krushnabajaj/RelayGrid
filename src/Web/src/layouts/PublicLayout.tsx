import { Globe, Mail } from "lucide-react";
import { useEffect } from "react";
import { Link, NavLink, Outlet, useLocation } from "react-router";
import { GitHubIcon, LinkedInIcon } from "../components/BrandIcons";
import { NavLogo } from "../components/Logo";
import { ThemeToggle } from "../components/ThemeToggle";
import { links, repoFile } from "../lib/links";

/**
 * Every navigation (including clicking the link for the page you're on) starts at the top, or at the section named in
 * the hash, instead of keeping the previous page's scroll position.
 */
function useScrollOnNavigate() {
  const location = useLocation();
  useEffect(() => {
    if (!location.hash) {
      window.scrollTo(0, 0);
      return;
    }
    const id = decodeURIComponent(location.hash.slice(1));
    // The target may render a frame later (lazy page), so try again once before giving up.
    const scroll = () => document.getElementById(id)?.scrollIntoView();
    if (!document.getElementById(id)) requestAnimationFrame(scroll);
    else scroll();
  }, [location.key, location.hash]);
}

export function PublicLayout() {
  useScrollOnNavigate();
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
          <div className="footer-grid">
            <div className="footer-brand stack-sm">
              <Link to="/" className="brand" aria-label="RelayGrid home">
                <NavLogo />
                <span className="brand-name">RelayGrid</span>
              </Link>
              <p>Reliable webhook delivery, job processing and observability on .NET 10, PostgreSQL and RabbitMQ.</p>
              <ul className="footer-social" aria-label="Elsewhere">
                <li>
                  <a href={links.github} target="_blank" rel="noopener noreferrer" aria-label="GitHub">
                    <GitHubIcon />
                  </a>
                </li>
                <li>
                  <a href={links.linkedin} target="_blank" rel="noopener noreferrer" aria-label="LinkedIn">
                    <LinkedInIcon />
                  </a>
                </li>
                <li>
                  <a href={links.portfolio} target="_blank" rel="noopener noreferrer" aria-label="Portfolio">
                    <Globe size={18} strokeWidth={1.5} aria-hidden="true" />
                  </a>
                </li>
                <li>
                  <a href={`mailto:${links.email}`} aria-label="Email">
                    <Mail size={18} strokeWidth={1.5} aria-hidden="true" />
                  </a>
                </li>
              </ul>
            </div>

            <nav className="footer-col" aria-labelledby="footer-product">
              <h2 id="footer-product" className="footer-heading">
                Product
              </h2>
              <ul>
                <li>
                  <Link to="/">Home</Link>
                </li>
                <li>
                  <Link to="/architecture">Architecture</Link>
                </li>
                <li>
                  <Link to="/app">Dashboard</Link>
                </li>
                <li>
                  <Link to="/app/demo">Guided demo</Link>
                </li>
              </ul>
            </nav>

            <nav className="footer-col" aria-labelledby="footer-help">
              <h2 id="footer-help" className="footer-heading">
                Help
              </h2>
              <ul>
                <li>
                  <Link to="/#getting-started">Getting started</Link>
                </li>
                <li>
                  <a href={repoFile("docs/TROUBLESHOOTING.md")} target="_blank" rel="noopener noreferrer">
                    Troubleshooting
                  </a>
                </li>
                <li>
                  <a href={repoFile("docs/ARCHITECTURE.md")} target="_blank" rel="noopener noreferrer">
                    Design docs
                  </a>
                </li>
                <li>
                  <a href={`${links.repo}/issues`} target="_blank" rel="noopener noreferrer">
                    Report an issue
                  </a>
                </li>
              </ul>
            </nav>

            <nav className="footer-col" aria-labelledby="footer-contact">
              <h2 id="footer-contact" className="footer-heading">
                Contact
              </h2>
              <ul>
                <li>
                  <a href={`mailto:${links.email}`}>{links.email}</a>
                </li>
                <li>
                  <a href={links.linkedin} target="_blank" rel="noopener noreferrer">
                    LinkedIn
                  </a>
                </li>
                <li>
                  <a href={links.portfolio} target="_blank" rel="noopener noreferrer">
                    Portfolio
                  </a>
                </li>
                <li>
                  <a href={links.github} target="_blank" rel="noopener noreferrer">
                    GitHub
                  </a>
                </li>
              </ul>
            </nav>
          </div>

          <div className="footer-bottom">
            <p>© 2026 Krushna Bajaj</p>
            <p>
              <a href={repoFile("LICENSE")} target="_blank" rel="noopener noreferrer">
                MIT licence
              </a>
              {" · "}
              <a href={links.repo} target="_blank" rel="noopener noreferrer">
                Source on GitHub
              </a>
            </p>
          </div>
        </div>
      </footer>
    </div>
  );
}
