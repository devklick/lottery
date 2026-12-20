import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// TODO: Need to fix this proxy to avoid cords issues
// For now I'm having to use a cors unblock browser plugin

// https://vitejs.dev/config/
export default defineConfig(() => {
  return {
    plugins: [react()],
    server: {
      // Aspire overrides this by passing --port
      port: 3000,
      proxy: {
        "/lotteryapi": {
          // Set by Aspire, via the UI's reference to the API in Lottery.AppHost
          target: process.env.API_HTTP ?? "http://localhost:5000",
          changeOrigin: false,
          secure: false,
          rewrite: (path) => path.replace(/^\/lotteryapi/, ""),
          configure: (proxy, _options) => {
            proxy.on("error", (err, _req, _res) => {
              console.log("Proxy error", err);
            });
            proxy.on("proxyReq", (proxyReq, _req, _res) => {
              const { method, protocol, host, path } = proxyReq;
              const headers = proxyReq.getHeaders();
              const data = { method, protocol, host, path, headers };
              console.log("Proxy request:", data);
            });
            proxy.on("proxyRes", (proxyRes, req, _res) => {
              console.log("Proxy response:", {
                status: proxyRes.statusCode,
                url: req.url,
                headers: proxyRes.headers,
              });
            });
          },
        },
      },
    },
  };
});
