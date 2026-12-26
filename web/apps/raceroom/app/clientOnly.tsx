/**
 * For a route that only the browser can draw. The server sends an empty page for it, so without this the tab
 * has no name until everything is loaded. Never shown in place of a page that is there already.
 */
export const CLIENT_ONLY = {
  ssr: false,
  pendingComponent: () => <title>Race Intelligence</title>,
  pendingMs: Infinity,
  pendingMinMs: 0,
} as const;
