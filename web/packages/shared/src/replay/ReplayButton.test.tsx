import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
} from '@tanstack/react-router';
import { act, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ReplayButton } from './ReplayButton';

async function renderButton() {
  const root = createRootRoute();
  const router = createRouter({
    routeTree: root.addChildren([
      createRoute({
        getParentRoute: () => root,
        path: '/',
        component: () => <ReplayButton sessionId="stored" />,
      }),
      createRoute({ getParentRoute: () => root, path: '/rooms/$roomId', component: () => null }),
    ]),
    history: createMemoryHistory({ initialEntries: ['/'] }),
  });
  await act(async () => void render(<RouterProvider router={router as never} />));
  return router;
}

const press = () => act(async () => screen.getByRole('button', { name: 'Replay' }).click());

describe('ReplayButton', () => {
  afterEach(() => {
    globalThis.__RIP_CONFIG__ = undefined;
    vi.unstubAllGlobals();
  });

  it('is not there when the server cannot play', async () => {
    await renderButton();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('opens the live screen of the replay', async () => {
    globalThis.__RIP_CONFIG__ = { replays: true };
    vi.stubGlobal('fetch', () =>
      Promise.resolve(Response.json({ replayId: '0198b1f0-0000-7000-8000-00000000000a' })),
    );
    const router = await renderButton();
    await press();

    expect(router.state.location.pathname).toBe('/rooms/0198b1f000007000800000000000000a');
  });

  it('says why it cannot, and can be tried again', async () => {
    globalThis.__RIP_CONFIG__ = { replays: true };
    vi.stubGlobal('fetch', () =>
      Promise.resolve(Response.json({ detail: '2 replays are playing already.' }, { status: 409 })),
    );
    await renderButton();
    await press();

    expect(screen.getByText('2 replays are playing already.')).toBeDefined();
    expect(screen.getByRole<HTMLButtonElement>('button').disabled).toBe(false);
  });
});
