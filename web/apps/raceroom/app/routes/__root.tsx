import { createRootRoute, HeadContent, Outlet, Scripts } from '@tanstack/react-router';
import type { ReactNode } from 'react';
import { LiveProvider } from '@race-intelligence/shared/live/LiveProvider.tsx';
import { AppShell } from '@race-intelligence/shared/ui/AppShell.tsx';
import { SimContext } from '@race-intelligence/shared/sim/sim.ts';
import sharedCss from '@race-intelligence/shared/ui/styles.css?url';
import { RACEROOM } from '../sim';
import raceRoomCss from '../styles.css?url';
import { RaceRoomStore } from '../telemetry/store';

/**
 * The document, and the one socket every route shares.
 *
 * `LiveProvider` lives here rather than per route on purpose: the hub keeps no per-viewer memory
 * across connections, so a socket torn down and reopened on every navigation would re-request the
 * room list, the tower and the focus stream each time a viewer opened a driver. One connection for
 * the lifetime of the page, re-stating its subscriptions as the URL changes, is both cheaper and
 * the only way a room survives a reconnect.
 */
export const Route = createRootRoute({
  head: () => ({
    meta: [
      { charSet: 'utf-8' },
      { name: 'viewport', content: 'width=device-width, initial-scale=1' },
      { title: 'Race Intelligence — RaceRoom' },
    ],
    links: [
      { rel: 'stylesheet', href: sharedCss },
      { rel: 'stylesheet', href: raceRoomCss },
    ],
  }),
  shellComponent: RootDocument,
  component: RootComponent,
});

function RootDocument({ children }: { children: ReactNode }) {
  return (
    <html lang="en">
      <head>
        <HeadContent />
      </head>
      <body>
        {children}
        <Scripts />
      </body>
    </html>
  );
}

function RootComponent() {
  return (
    <SimContext value={RACEROOM}>
      <LiveProvider createStore={() => new RaceRoomStore()}>
        <AppShell>
          <Outlet />
        </AppShell>
      </LiveProvider>
    </SimContext>
  );
}
