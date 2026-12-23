import { fileURLToPath } from 'node:url';
import { defineConfig } from 'astro/config';
import react from '@astrojs/react';
import tailwindcss from '@tailwindcss/vite';

const host = '127.0.0.1';
const port = 4321;
const authority = `${host}:${port}`;

export default defineConfig({
  output: 'static',
  integrations: [react()],
  devToolbar: { enabled: false },
  server: { host, port },
  vite: {
    plugins: [
      tailwindcss(),
      {
        name: 'local-dev-requests',
        enforce: 'pre',
        configureServer(server) {
          if (!server.httpServer) return;
          const { logger } = server.config;
          const report = logger.error.bind(logger);
          logger.error = (message, options) => {
            if (message.includes('/api/v1/')) report('Local API proxy request failed');
            else report(message, options);
          };
          const options = server.config.server;
          if (options.host !== host || options.port !== port) {
            throw new Error('Development server requires ' + authority);
          }
          server.middlewares.use((req, res, next) => {
            const { host: hosts, origin: origins } = req.headersDistinct;
            if (hosts?.length !== 1 || hosts[0] !== authority ||
                (origins && (origins.length !== 1 || origins[0] !== 'http://' + authority))) {
              res.writeHead(403).end();
              return;
            }
            next();
          });
        },
      },
    ],
    server: {
      strictPort: true,
      cors: false,
      fs: {
        strict: true,
        allow: ['./', '../node_modules'].map(path => fileURLToPath(new URL(path, import.meta.url))),
      },
      proxy: {
        '^/api(?:/|[?]|$)': { target: 'http://127.0.0.1:8000', changeOrigin: false },
      },
    },
  },
});
