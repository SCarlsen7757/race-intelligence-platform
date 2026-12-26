import { tanstackStart } from '@tanstack/react-start/plugin/vite';
import viteReact from '@vitejs/plugin-react';
import { defineConfig } from 'vite';
import { BASE } from './base.ts';
import usual from './dashboard.json' with { type: 'json' };
import { parseSettings } from './settings.ts';

const replays = process.env.REPLAY_URL;

/**
 * `srcDirectory: 'app'`: `app/routes` is the URL surface, and the rest is what only RaceRoom has.
 * Everything else comes from `packages/shared`.
 */
export default defineConfig({
  // The router takes it from here.
  base: BASE,
  plugins: [tanstackStart({ srcDirectory: 'app' }), viteReact()],

  // A built dashboard is told by server.mjs.
  define: {
    __REPLAYS__: JSON.stringify(Boolean(replays)),
    __CAR_CLASSES__: JSON.stringify(parseSettings(JSON.stringify(usual)).settings.carClasses),
  },

  server: {
    // Aspire gives each web app a PORT, which Vite does not read itself.
    port: Number(process.env.PORT ?? 3000),
    // The browser sees one address, as it does behind the gateway (deploy/gateway).
    proxy: {
      '/live': { target: process.env.HUB_URL ?? 'http://localhost:5044', ws: true },
      [`${BASE}api`]: {
        target: process.env.READ_URL ?? 'http://localhost:5049',
        rewrite: (path) => path.slice(BASE.length - 1),
      },
      ...(replays && {
        // What replayProxy.mjs does for the built server.
        [`${BASE}replays`]: {
          target: replays,
          rewrite: (path) => `/api/${path.slice(BASE.length)}`,
        },
      }),
    },
  },
});
