import { Link } from "react-router";
import { ChevronRight } from "lucide-react";
import { moreItems } from "../../layouts/navigation";
import { PageHeader } from "../../components/PageHeader";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

/** The rest of the navigation for the mobile tab bar's "More" tab. */
export function More() {
  useDocumentTitle("More");
  return (
    <>
      <PageHeader title="More" />
      <nav aria-label="More screens">
        <ul className="more-list">
          {moreItems.map(({ to, label, icon: Icon }) => (
            <li key={to}>
              <Link to={to} className="more-link">
                <Icon size={20} strokeWidth={1.5} aria-hidden="true" />
                <span>{label}</span>
                <ChevronRight size={16} strokeWidth={1.5} aria-hidden="true" className="more-chevron" />
              </Link>
            </li>
          ))}
        </ul>
      </nav>
    </>
  );
}
