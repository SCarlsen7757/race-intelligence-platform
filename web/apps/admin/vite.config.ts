import viteReact from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

const identity = process.env.IDENTITY_URL ?? 'http://localhost:5051';

/**
 * The admin portal: static files, served by `RaceIntelligence.Identity.Api` from the address its
 * API is on. The dev server passes `/admin/api` and `/sims` on, so the browser sees one address here too.
 */
export default defineConfig({
  base: '/admin/',
  plugins: [viteReact()],

  // The service's content security policy allows files from its own address and nothing inline.
  build: { assetsInlineLimit: 0 },

  server: {
    port: Number(process.env.PORT ?? 3001),
    proxy: { '/admin/api': identity, '/sims': identity },
  },
});
