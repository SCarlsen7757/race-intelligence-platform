import { Page } from '@race-intelligence/shared/ui/Page.tsx';
import { createRouter } from '@tanstack/react-router';
import { routeTree } from './routeTree.gen';

/** Router options the tests share with the real router. */
export const ROUTER_DEFAULTS = {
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
  return createRouter({
    routeTree,
    defaultPreload: 'intent',
    scrollRestoration: true,
    ...ROUTER_DEFAULTS,
  });
}
