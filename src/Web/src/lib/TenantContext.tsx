import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { clearSession, getSession, saveSession, type Session } from "../api/session";

interface SessionContextValue {
  session: Session | null;
  signIn: (session: Session) => void;
  signOut: () => void;
}

const SessionContext = createContext<SessionContextValue | null>(null);

/** Holds the API key the dashboard calls the Gateway with (see api/session.ts). */
export function SessionProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [session, setSession] = useState(getSession);

  const replace = useCallback(
    (next: Session | null) => {
      if (next) saveSession(next);
      else clearSession();
      setSession(next);
      // Drop every cached response: it belongs to the previous key's tenant.
      queryClient.removeQueries({ predicate: (query) => query.queryKey[0] !== "health" });
    },
    [queryClient],
  );

  const value = useMemo(
    () => ({ session, signIn: (next: Session) => replace(next), signOut: () => replace(null) }),
    [session, replace],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionContextValue {
  const value = useContext(SessionContext);
  if (!value) throw new Error("useSession must be used inside SessionProvider");
  return value;
}

/**
 * The scope for cached queries: the key prefix (non-secret), so data from one key's tenant is never shown under
 * another. Pages use it only as the first element of their query keys.
 */
export function useTenant(): { tenant: string } {
  const { session } = useSession();
  return { tenant: session?.prefix ?? "signed-out" };
}
