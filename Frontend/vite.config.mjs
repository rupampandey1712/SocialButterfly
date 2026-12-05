import { defineConfig, transformWithEsbuild, loadEnv } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import fs from "node:fs";
import https from "node:https";
import { fileURLToPath } from "node:url";

const sourceFilePattern = /[\\/]src[\\/].*\.[jt]sx?$/;
const jsSourceFilePattern = /[\\/]src[\\/].*\.js$/;
const certificatePath = fileURLToPath(new URL("../storage/https/socialmedia.pem", import.meta.url));
const keyPath = fileURLToPath(new URL("../storage/https/socialmedia.key", import.meta.url));
const localTls = fs.existsSync(certificatePath) && fs.existsSync(keyPath)
  ? { cert: fs.readFileSync(certificatePath), key: fs.readFileSync(keyPath) } : undefined;
const backendAgent = localTls ? new https.Agent({ ca: localTls.cert }) : undefined;
// An HTTPS agent can only reach HTTPS targets; a plain http:// VITE_API_ORIGIN (e.g. `dotnet run`) uses the default agent.
const apiOrigin = (
  process.env.VITE_API_ORIGIN ||
  loadEnv("development", process.cwd(), "").VITE_API_ORIGIN ||
  ""
).replace(/\/$/, "");

// Same hardening headers the API sends (CSP is applied by the API/nginx in production;
// Vite's dev server needs inline scripts for hot reload).
const securityHeaders = {
  "X-Content-Type-Options": "nosniff",
  "X-Frame-Options": "DENY",
  "Referrer-Policy": "strict-origin-when-cross-origin",
  "Permissions-Policy": "camera=(), microphone=(), geolocation=(), payment=()",
};

const proxyAgent = (apiOrigin || "https:").startsWith("http:") ? undefined : backendAgent;

export default defineConfig({
  preview: {
    headers: securityHeaders,
  },
  server: {
    https: localTls,
    headers: securityHeaders,
    proxy: {
      "/api": {
        target: apiOrigin || "https://localhost:8443",
        changeOrigin: true,
        secure: true,
        agent: proxyAgent,
        // The SignalR chat hub (/api/hubs/chat) upgrades to a WebSocket.
        ws: true,
      },
      ...Object.fromEntries(["/Images", "/posts", "/stories", "/music", "/ai-images"].map((path) => [path, {
        target: apiOrigin || "https://localhost:8443", changeOrigin: true, secure: true, agent: proxyAgent,
      }])),
    },
  },
  plugins: [
    {
      name: "configure-api-origin",
      enforce: "pre",
      transform(code, id) {
        if (!sourceFilePattern.test(id) || !code.includes("https://localhost:7151")) {
          return null;
        }

        // Legacy absolute URLs become same-origin paths: the session cookie is SameSite=Strict
        // and HttpOnly, so the browser must reach the API through this proxy (or nginx/app in
        // Docker), never cross-origin. VITE_API_ORIGIN only sets where the proxy forwards.
        return code.replaceAll("https://localhost:7151", "");
      },
    },
    {
      name: "load-js-as-jsx",
      async transform(code, id) {
        if (!jsSourceFilePattern.test(id)) {
          return null;
        }

        return transformWithEsbuild(code, id, {
          loader: "jsx",
          jsx: "automatic",
        });
      },
    },
    react(),
    tailwindcss(),
  ],
  optimizeDeps: {
    esbuildOptions: {
      loader: {
        ".js": "jsx",
      },
    },
  },
});
