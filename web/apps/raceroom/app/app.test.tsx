import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { act, fireEvent, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type {
  LiveViewMessage,
  TowerSnapshotMessage,
} from '@race-intelligence/shared/live/contracts.ts';
import { stubFetch, type FetchStub } from '@race-intelligence/shared/testing/stubFetch.ts';
import { Route as room } from './routes/rooms.$roomId';
import { allSent, FakeWebSocket, socket } from './testing/fakeWebSocket';
import { renderApp } from './testing/renderApp';

const roomList: LiveViewMessage & { type: 'roomList' } = {
  type: 'roomList',
  rooms: [
    {
      roomId: 'room-1',
      gameKey: 'raceroom',
      trackName: 'Spa',
      layoutName: 'Grand Prix',
      sessionType: 2,
      driverCount: 2,
      isReplay: false,
      recordingIds: [],
      publishers: [
        {
          clientId: 'client-1',
          clientName: 'Gaming PC',
          driverName: 'Mark',
          simDriverId: '4242',
          connectedAtUtc: new Date().toISOString(),
        },
      ],
      lastUpdatedAtUtc: new Date().toISOString(),
    },
  ],
};

const tower: TowerSnapshotMessage = {
  type: 'towerSnapshot',
  roomId: 'room-1',
  capturedAtUtc: new Date().toISOString(),
  sessionSeconds: 0,
  drivers: [
    {
      driverKey: 'id:4242',
      displayName: 'Mark Carlsen',
      isComputer: false,
      position: 1,
      completedLaps: 3,
      previousLapMs: 102_500,
      bestLapMs: 102_000,
      currentSectorMs: [],
      previousSectorMs: [],
      bestSectorMs: [],
      pitStopStatus: -1,
      finishStatus: 0,
      tier: 'Self',
    },
    {
      driverKey: 'id:9',
      displayName: 'Rival',
      isComputer: false,
      position: 2,
      completedLaps: 3,
      currentSectorMs: [],
      previousSectorMs: [],
      bestSectorMs: [],
      pitStopStatus: -1,
      finishStatus: 0,
      tier: 'Observed',
    },
  ],
};

describe('the dashboard', () => {
  let reads: FetchStub;

  beforeEach(() => {
    FakeWebSocket.instances = [];
    vi.stubGlobal('WebSocket', FakeWebSocket);
    reads = stubFetch({ '/api/v1/sessions': { body: { sessions: [] } } });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    reads.restore();
  });

  /**
   * The two-origin change in one assertion. The dashboard is served by a Node process now, so a
   * socket opened against the page's own origin would reach the dev server, not the hub — and
   * would fail in a way that looks like the hub being down.
   */
  it('opens its socket against the configured hub, not the page it was served from', async () => {
    await renderApp();
    await act(async () => {});

    expect(socket().url).toBe('ws://localhost:5044/live/view');
    expect(socket().url).not.toContain(window.location.host);
  });

  it('shows the sessions the hub reports', async () => {
    await renderApp();
    await act(async () => {
      socket().deliver(roomList);
    });

    expect(screen.getByText('Spa, Grand Prix')).toBeDefined();
    await expectAccessible();
  });

  /** Watching a race must not depend on the service that keeps the old ones. */
  it('shows live sessions while the stored ones cannot be read', async () => {
    reads.restore();
    reads = stubFetch({ '/api/v1/sessions': { status: 503, body: {} } });

    await renderApp();
    await act(async () => {
      socket().deliver(roomList);
    });

    expect(screen.getByText('Spa, Grand Prix')).toBeDefined();
    expect(screen.getByText('The stored sessions could not be loaded.')).toBeDefined();
  });

  /** One hub serves every game, and this dashboard can only read RaceRoom's cars. */
  it("leaves out another game's session, and says so when a link opens one", async () => {
    const other: LiveViewMessage = {
      type: 'roomList',
      rooms: [{ ...roomList.rooms[0]!, gameKey: 'other', trackName: 'Monza' }, ...roomList.rooms],
    };
    const app = await renderApp();
    await act(async () => {
      socket().deliver(other);
    });

    expect(screen.getByText('Spa, Grand Prix')).toBeDefined();
    expect(screen.queryByText(/Monza/)).toBeNull();
    app.unmount();

    await renderApp('/rooms/room-1');
    await act(async () => {
      socket().deliver(other);
    });

    expect(screen.getByText('Not a RaceRoom session')).toBeDefined();
  });

  /** The whole first slice from the browser's side: pick a session, see the field. */
  it('watches a session and renders its timing tower', async () => {
    const app = await renderApp();
    await act(async () => {
      socket().deliver(roomList);
    });

    await act(async () => {
      screen.getByRole('link', { name: /Spa/ }).click();
    });

    expect(app.currentPath()).toBe('/rooms/room-1');
    expect(allSent()).toContainEqual({ type: 'watchRoom', roomId: 'room-1' });

    await act(async () => {
      socket().deliver(tower);
    });

    expect(screen.getByRole('row', { name: /Mark Carlsen.*1:42\.500/ })).toBeDefined();
    expect(screen.getByRole('row', { name: /Rival/ })).toBeDefined();
  });

  /** Two drivers can each get a room before the hub sees that they are in the same race. */
  it('goes along to the room that this one became part of, with the same driver', async () => {
    vi.stubGlobal('innerWidth', 1920);
    const app = await renderApp('/rooms/room-1');
    await act(async () => {
      socket().deliver(roomList);
      socket().deliver(tower);
    });
    const choose = () => screen.getByRole<HTMLSelectElement>('combobox', { name: /driver/i });
    await act(async () => {
      fireEvent.change(choose(), { target: { value: 'id:9' } });
    });
    await act(async () => screen.getByRole('button', { name: 'Edit' }).click());

    await act(async () => {
      socket().deliver({ type: 'roomMoved', roomId: 'room-1', movedTo: 'room-2' });
    });
    expect(app.currentPath()).toBe('/rooms/room-2');
    expect(allSent()).toContainEqual({ type: 'watchRoom', roomId: 'room-2' });

    await act(async () => {
      socket().deliver({ ...tower, roomId: 'room-2' });
    });
    expect(choose().value).toBe('id:9');
    // Nor does it end Edit, with what there is to cancel.
    expect(screen.getByRole('button', { name: 'Cancel' })).toBeDefined();

    await act(async () => {
      socket().deliver({ type: 'roomMoved', roomId: 'room-2', movedTo: 'room-3' });
    });
    await act(async () => {
      socket().deliver({ ...tower, roomId: 'room-3' });
    });
    expect(app.currentPath()).toBe('/rooms/room-3');
    expect(choose().value).toBe('id:9');
  });

  /**
   * The hub keeps a room alive for thirty seconds after its last frame, so a socket that drops and
   * returns inside that window must resume the same room rather than dumping the viewer back to
   * the list. It can only do that by re-stating the subscription — the hub holds no per-viewer
   * memory across connections.
   */
  it('re-states its subscription after a reconnect', async () => {
    await renderApp('/rooms/room-1');
    await act(async () => {
      socket().deliver(roomList);
    });

    const dropped = socket();
    await act(async () => {
      dropped.close();
      // Past the first reconnect delay.
      await new Promise((resolve) => setTimeout(resolve, 700));
    });

    expect(FakeWebSocket.instances.length).toBeGreaterThan(1);
    expect(socket().sent).toContainEqual({ type: 'watchRoom', roomId: 'room-1' });
  });

  it('has a way back from an address that leads nowhere', async () => {
    const app = await renderApp('/rooms/room-1/nothing');
    expect(screen.getByRole('heading', { name: 'Page not found' })).toBeDefined();
    await expectAccessible();

    await act(async () => screen.getByRole('link', { name: 'Sessions' }).click());
    expect(app.currentPath()).toBe('/');
  });

  it('has a way back from a page that breaks, and can try it again', async () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {});
    vi.spyOn(console, 'warn').mockImplementation(() => {});
    const route = room.options as unknown as { component: () => null };
    const broken = vi.spyOn(route, 'component').mockImplementation(() => {
      throw new Error('broken');
    });
    await renderApp('/rooms/room-1');
    expect(screen.getByRole('heading', { name: 'The page could not be shown' })).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sessions' })).toBeDefined();
    await expectAccessible();

    broken.mockRestore();
    await act(async () => screen.getByRole('button', { name: 'Try again' }).click());
    expect(screen.getByRole('heading', { name: 'Session' })).toBeDefined();
    log.mockRestore();
    vi.restoreAllMocks();
  });

  it('reports a lost connection rather than looking live', async () => {
    await renderApp();
    await act(async () => {
      socket().deliver(roomList);
    });

    expect(screen.queryByText(/Connecting to live data/)).toBeNull();

    await act(async () => {
      socket().close();
    });

    expect(screen.getByText(/Connecting to live data/)).toBeDefined();
  });

  it("shows the hub's answer when a driver has no telemetry", async () => {
    await renderApp();
    await act(async () => {
      socket().deliver({
        type: 'error',
        code: 'noTelemetryForDriver',
        message: 'That driver is not running a collector, so only timing is available for them.',
        driverKey: '2',
      });
    });

    expect(screen.getByText(/not running a collector/)).toBeDefined();
  });
});
