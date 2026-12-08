import "@testing-library/jest-dom/vitest";
import { afterEach, beforeEach } from "vitest";
import { cleanup } from "@testing-library/react";
import { saveSession } from "../api/session";

/** A syntactically valid key; tests never reach a real Gateway. */
export const TEST_API_KEY = "rg_abcdefghijkl_" + "A".repeat(43);

// jsdom has no layout, so window.scrollTo only logs "Not implemented". Pages scroll on navigation.
window.scrollTo = () => {};

beforeEach(() => {
  // Dashboard pages need an API key; tests about the signed-out state clear it.
  saveSession({ apiKey: TEST_API_KEY, prefix: TEST_API_KEY.slice(0, 15), kind: "key" });
});

afterEach(() => {
  cleanup();
  localStorage.clear();
  sessionStorage.clear();
  document.documentElement.removeAttribute("data-theme");
});
