import { Link, useLocation } from "react-router";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { CheckCircle2, Plus } from "lucide-react";
import { listEndpoints } from "../../api/endpoints";
import { queryKeys } from "../../api/queryKeys";
import { PageHeader } from "../../components/PageHeader";
import { Pager } from "../../components/Pager";
import { EmptyState, ErrorState, LoadingState, Notice } from "../../components/States";
import { EnabledPill } from "../../components/StatusPill";
import { formatDateTime, formatMs } from "../../lib/format";
import { useCursorPager } from "../../lib/useCursorPager";
import { useTenant } from "../../lib/TenantContext";
import { useDocumentTitle } from "../../lib/useDocumentTitle";

export const ENDPOINTS_PAGE_SIZE = 20;

export function EndpointsList() {
  useDocumentTitle("Endpoints");
  const { tenant } = useTenant();
  const pager = useCursorPager();
  const location = useLocation();
  const deletedUrl = (location.state as { deleted?: string } | null)?.deleted;
  const query = useQuery({
    queryKey: queryKeys.endpointPage(tenant, pager.cursor),
    queryFn: ({ signal }) => listEndpoints({ limit: ENDPOINTS_PAGE_SIZE, cursor: pager.cursor }, signal),
    placeholderData: keepPreviousData,
  });

  const newButton = (
    <Link to="/app/endpoints/new" className="btn btn-primary">
      <Plus size={16} strokeWidth={1.5} aria-hidden="true" /> New endpoint
    </Link>
  );

  return (
    <>
      <PageHeader
        title="Endpoints"
        lede="URLs that receive webhooks. Newest first. Deleted endpoints are hidden and no longer receive events."
        actions={newButton}
      />

      {deletedUrl && (
        <Notice tone="succeeded" role="status" icon={<CheckCircle2 size={16} strokeWidth={1.5} aria-hidden="true" />}>
          Deleted <span className="mono break">{deletedUrl}</span>.
        </Notice>
      )}

      {query.isPending ? (
        <LoadingState label="Loading endpoints" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={() => void query.refetch()} />
      ) : query.data.data.length === 0 && !pager.hasNewer ? (
        <EmptyState title="No endpoints yet">
          An endpoint is a URL you own. Create one, then subscribe it to event types such as invoice.paid, or * for
          every type.
        </EmptyState>
      ) : (
        <div>
          <div className="table-wrap responsive" aria-busy={query.isFetching}>
            <table className="table responsive">
              <caption className="visually-hidden">Endpoints, newest first</caption>
              <thead>
                <tr>
                  <th scope="col">URL</th>
                  <th scope="col">Status</th>
                  <th scope="col">Retry policy</th>
                  <th scope="col" className="num">
                    Timeout
                  </th>
                  <th scope="col">Created</th>
                </tr>
              </thead>
              <tbody>
                {query.data.data.map((e) => (
                  <tr key={e.id}>
                    <td data-label="URL" className="min-w-0">
                      <div className="stack-tight">
                        <Link to={`/app/endpoints/${e.id}`} className="mono break">
                          {e.url}
                        </Link>
                        {e.description && <span className="caption muted break">{e.description}</span>}
                      </div>
                    </td>
                    <td data-label="Status">
                      <EnabledPill enabled={e.enabled} />
                    </td>
                    <td data-label="Retry policy" className="mono">
                      {e.retryPolicy}
                    </td>
                    <td data-label="Timeout" className="num mono">
                      {formatMs(e.timeoutMs)}
                    </td>
                    <td data-label="Created" className="num">
                      <time dateTime={e.createdAt}>{formatDateTime(e.createdAt)}</time>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager
            pageNumber={pager.pageNumber}
            hasNewer={pager.hasNewer}
            nextCursor={query.data.nextCursor}
            onNewer={pager.newer}
            onOlder={pager.older}
            busy={query.isFetching}
          />
        </div>
      )}
    </>
  );
}
