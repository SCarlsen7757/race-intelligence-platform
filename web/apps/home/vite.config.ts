import viteReact from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

/**
 * The landing page: static files, which are part of the gateway's image. The dev server passes `/sims` on. The
 * dashboards it links to are not there.
 */
export default defineConfig({
  plugins: [viteReact()],

  // The gateway's content security policy allows files from its own address and nothing inline.
  build: { assetsInlineLimit: 0 },

  server: {
    port: Number(process.env.PORT ?? 3002),
    proxy: { '/sims': process.env.IDENTITY_URL ?? 'http://localhost:5051' },
  },
});
