import { Link } from "react-router";
import { useDocumentTitle } from "../lib/useDocumentTitle";

export function NotFound({ inApp = false }: { inApp?: boolean }) {
  useDocumentTitle("Not found");
  const body = (
    <div className="state">
      <h1 className="page-title">Page not found</h1>
      <p>There is nothing at this address. It may be a screen that has not been built yet.</p>
      <Link to={inApp ? "/app" : "/"} className="btn btn-secondary">
        {inApp ? "Back to overview" : "Back to home"}
      </Link>
    </div>
  );
  return inApp ? body : <div className="site-section"><div className="site-section-inner">{body}</div></div>;
}
