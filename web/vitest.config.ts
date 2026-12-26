import viteReact from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

/**
 * Runs the tests of every package and app, separate from each app's `vite.config.ts`, and deliberately without the TanStack Start plugin.
 *
 * The tests exercise components, the live store and the router's URL handling; none of that needs
 * the server build, the route-tree code generation or the SSR environments the Start plugin sets
 * up. Loading it here would make every unit test depend on a generated file being current, which
 * is a slow and confusing way to fail.
 */
export default defineConfig({
  plugins: [viteReact()],

  define: { __REPLAYS__: 'false', __CAR_CLASSES__: '[]' },

  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./vitest.setup.ts'],
  },
});
