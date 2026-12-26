import { createRootRoute, HeadContent, Outlet, Scripts } from '@tanstack/react-router';
import type { ReactNode } from 'react';
import { FONT } from '@race-intelligence/shared/ui/font.ts';
import { LiveProvider } from '@race-intelligence/shared/live/LiveProvider.tsx';
import { SimBaseContext } from '@race-intelligence/shared/sim/sim.ts';
import { RACEROOM_BASE } from '../simBase';
import css from '../styles.css?url';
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
      // The window is dark before the stylesheet is there.
      { name: 'color-scheme', content: 'dark' },
      { name: 'text-scale', content: 'scale' },
    ],
    links: [
      { rel: 'stylesheet', href: css },
      // Otherwise it is only asked for once the stylesheet has been read.
      { rel: 'preload', href: FONT, as: 'font', type: 'font/woff2', crossOrigin: 'anonymous' },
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
    <SimBaseContext value={RACEROOM_BASE}>
      <LiveProvider createStore={() => new RaceRoomStore()}>
        <Outlet />
      </LiveProvider>
    </SimBaseContext>
  );
}
