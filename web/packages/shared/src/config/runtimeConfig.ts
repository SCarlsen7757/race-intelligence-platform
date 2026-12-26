declare global {
  /** What this server can do. `server.mjs` writes it into the page before any script of the app runs. */
  var __RIP_CONFIG__: { readonly replays: boolean } | undefined;
}

/** Whether stored sessions can be played on this server. The development server writes nothing into the page. */
export function replaysAreOn(): boolean {
  return globalThis.__RIP_CONFIG__?.replays ?? __REPLAYS__;
}
