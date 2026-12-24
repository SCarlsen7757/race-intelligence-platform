import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
} from '@tanstack/react-router';
import { act, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { LiveRoomSummary } from '../live/contracts';
import { ReplayButton } from './ReplayButton';

const ROOM = 'replay-0198b1f000007000800000000000000a';

/** What the hub says is live. */
const hub = vi.hoisted(() => {
  let rooms: { roomId: string }[] = [];
  const listeners = new Set<() => void>();
  return {
    read: () => rooms,
    listen: (listener: () => void) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    say: (...roomIds: string[]) => {
      rooms = roomIds.map((roomId) => ({ roomId }));
      listeners.forEach((listener) => listener());
    },
  };
});

vi.mock('../live/useLive', async () => {
  const { useSyncExternalStore } = await import('react');
  return { useRooms: () => useSyncExternalStore(hub.listen, hub.read) as LiveRoomSummary[] };
});

async function renderButton() {
  const root = createRootRoute();
  const router = createRouter({
    routeTree: root.addChildren([
      createRoute({
        getParentRoute: () => root,
        path: '/',
        component: () => <ReplayButton sessionId="stored" driver={3} />,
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
    hub.say();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('is not there when the server cannot play', async () => {
    await renderButton();
    expect(screen.queryByRole('button')).toBeNull();
  });

  const start = async (sessionId = 'stored') => {
    globalThis.__RIP_CONFIG__ = { replays: true };
    vi.stubGlobal('fetch', () =>
      Promise.resolve(
        Response.json({ replayId: '0198b1f0-0000-7000-8000-00000000000a', sessionId }),
      ),
    );
    const router = await renderButton();
    await press();
    return router;
  };

  it('opens the live screen once the replay is live', async () => {
    const router = await start();
    expect(router.state.location.pathname).toBe('/');

    await act(async () => hub.say('another', ROOM));
    expect(router.state.location.href).toBe(`/rooms/${ROOM}?driver=3`);
  });

  it('chooses nobody when the session is part of another one now', async () => {
    const router = await start('another');
    await act(async () => hub.say(ROOM));

    expect(router.state.location.href).toBe(`/rooms/${ROOM}`);
  });

  it('says so when the replay does not become live', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    await start();
    await act(async () => vi.advanceTimersByTime(10_000));

    expect(screen.getByText(/did not reach the live service/)).toBeDefined();
    expect(screen.getByRole<HTMLButtonElement>('button').disabled).toBe(false);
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
