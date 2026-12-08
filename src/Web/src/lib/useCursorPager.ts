import { useCallback, useState } from "react";

/**
 * Keyset pagination state. The API only pages forward ("older"), so we keep the cursors we came
 * through and pop them to go back to newer pages.
 */
export function useCursorPager() {
  const [stack, setStack] = useState<(string | null)[]>([null]);
  const cursor = stack[stack.length - 1] ?? null;

  const older = useCallback((next: string) => setStack((s) => [...s, next]), []);
  const newer = useCallback(() => setStack((s) => (s.length > 1 ? s.slice(0, -1) : s)), []);
  const reset = useCallback(() => setStack([null]), []);

  return { cursor, pageNumber: stack.length, hasNewer: stack.length > 1, older, newer, reset };
}
