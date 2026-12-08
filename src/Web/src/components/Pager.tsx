import { ArrowLeft, ArrowRight } from "lucide-react";

interface PagerProps {
  pageNumber: number;
  hasNewer: boolean;
  nextCursor: string | null | undefined;
  onNewer: () => void;
  onOlder: (cursor: string) => void;
  busy?: boolean;
}

/** Cursor pagination controls ("← Newer", "Older →"), per DESIGN_SYSTEM §5 Table. */
export function Pager({ pageNumber, hasNewer, nextCursor, onNewer, onOlder, busy }: PagerProps) {
  if (!hasNewer && !nextCursor) return null;
  return (
    <nav className="pager" aria-label="Pagination">
      <button type="button" className="btn btn-secondary btn-sm" onClick={onNewer} disabled={!hasNewer || busy}>
        <ArrowLeft size={14} strokeWidth={1.5} aria-hidden="true" /> Newer
      </button>
      <span className="muted caption num">Page {pageNumber}</span>
      <button
        type="button"
        className="btn btn-secondary btn-sm"
        onClick={() => nextCursor && onOlder(nextCursor)}
        disabled={!nextCursor || busy}
      >
        Older <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
      </button>
    </nav>
  );
}
