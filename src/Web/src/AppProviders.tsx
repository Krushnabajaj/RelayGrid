import type { ReactNode } from "react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { ApiError } from "./api/client";
import { SessionProvider } from "./lib/TenantContext";

export function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 10_000,
        // Retrying a 4xx never helps, except 429: it is retried after the Gateway's Retry-After (sandboxes allow
        // 2 requests a second). Transient network or 5xx failures are retried once.
        retry: (failureCount, error) => {
          if (error instanceof ApiError && error.status === 429) return failureCount < 3;
          if (error instanceof ApiError && error.status >= 400 && error.status < 500) return false;
          return failureCount < 1;
        },
        retryDelay: (attempt, error) =>
          error instanceof ApiError && error.retryAfterSeconds !== null ? Math.min(error.retryAfterSeconds, 10) * 1000 : Math.min(1000 * 2 ** attempt, 8000),
      },
      mutations: { retry: false },
    },
  });
}

export function AppProviders({ queryClient, children }: { queryClient: QueryClient; children: ReactNode }) {
  return (
    <QueryClientProvider client={queryClient}>
      <SessionProvider>{children}</SessionProvider>
    </QueryClientProvider>
  );
}
