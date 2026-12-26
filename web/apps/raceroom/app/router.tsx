import { Page } from '@race-intelligence/shared/ui/Page.tsx';
import { PageProblem } from '@race-intelligence/shared/ui/PageProblem.tsx';
import { createRouter } from '@tanstack/react-router';
import { getGlobalStartContext } from '@tanstack/react-start';
import { routeTree } from './routeTree.gen';

/** Router options the tests share with the real router. */
export const ROUTER_DEFAULTS = {
  defaultErrorComponent: () => <PageProblem title="The page could not be shown" />,
  defaultNotFoundComponent: () => <Page title="Page not found">{null}</Page>,
};

/**
 * The router TanStack Start boots, on the server and in the browser.
 *
 * `defaultPreload: 'intent'` costs the live routes nothing: their data arrives over the socket
 * rather than from a loader. A stored session is read over HTTP, so there the fetch starts when the
 * pointer reaches the link.
 */
export function getRouter() {
  // From server.mjs, for the scripts in the page. In the browser the router reads it off the page itself.
  const { nonce } = (getGlobalStartContext() ?? {}) as { nonce?: string };

  return createRouter({
    routeTree,
    defaultPreload: 'intent',
    scrollRestoration: true,
    ...(nonce !== undefined && { ssr: { nonce } }),
    ...ROUTER_DEFAULTS,
  });
}
