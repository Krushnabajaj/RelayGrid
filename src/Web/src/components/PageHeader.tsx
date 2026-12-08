import type { ReactNode } from "react";
import { Link } from "react-router";

interface PageHeaderProps {
  title: ReactNode;
  lede?: ReactNode;
  actions?: ReactNode;
  back?: { to: string; label: string };
}

export function PageHeader({ title, lede, actions, back }: PageHeaderProps) {
  return (
    <div className="page-header">
      <div className="min-w-0">
        {back && (
          <p className="breadcrumb">
            <Link to={back.to}>← {back.label}</Link>
          </p>
        )}
        <h1 className="page-title break">{title}</h1>
        {lede && <p className="lede">{lede}</p>}
      </div>
      {actions && <div className="btn-row">{actions}</div>}
    </div>
  );
}
