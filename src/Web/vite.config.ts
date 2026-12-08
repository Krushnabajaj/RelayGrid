/// <reference types="vitest/config" />
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Every API call goes to the RelayGrid Gateway on localhost:5100 (docs/DEPLOYMENT.md), which authenticates the API
// key and forwards to the services. Proxying keeps the browser on one origin, so nothing needs CORS. In the full
// local stack the Gateway also serves the built app itself (Gateway:WebRoot), so the dev server is optional.
const gateway = "http://localhost:5100";

const proxy = {
  "/v1": { target: gateway, changeOrigin: true },
  "/health": { target: gateway, changeOrigin: true },
};

export default defineConfig({
  plugins: [react()],
  server: {
    host: "localhost",
    port: 5180,
    strictPort: true,
    proxy,
  },
  preview: {
    host: "localhost",
    port: 5181,
    strictPort: true,
    proxy,
  },
  build: {
    sourcemap: true,
  },
  test: {
    environment: "jsdom",
    globals: false,
    setupFiles: ["./src/test/setup.ts"],
    // Process our own stylesheets so the token guard test can read them with ?raw.
    css: { include: [/src[\\/]styles[\\/].+\.css/] },
    restoreMocks: true,
    // Node 25+ has its own global localStorage, which hides jsdom's. Turn it off
    // so the tests get the browser version on every Node release.
    poolOptions: { forks: { execArgv: ["--no-experimental-webstorage"] } },
  },
});
