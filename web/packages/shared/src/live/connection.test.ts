import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LiveConnection, SILENCE_MS } from './connection';
import type {
  LiveRoomSummary,
  LiveViewCommand,
  LiveViewMessage,
  TowerSnapshotMessage,
} from './contracts';
import { LiveStore } from './store';
import { sentText } from '../testing/sentText';

/**
 * A scriptable stand-in for the browser's WebSocket, as `app.test.tsx` uses.
 *
 * Duplicated rather than shared because the two tests want different things from it: that one
 * drives the whole app through the router, this one holds a connection and a store side by side so
 * it can ask what a dropped socket did to the race so far. Extracting a common fake would couple an
 * integration test to a unit test for four lines of code.
 */
class FakeWebSocket {
  static readonly OPEN = 1;
  static instances: FakeWebSocket[] = [];

  readyState = FakeWebSocket.OPEN;
  sent: LiveViewCommand[] = [];

  onopen: (() => void) | null = null;
  onmessage: ((event: MessageEvent<string>) => void) | null = null;
  onclose: (() => void) | null = null;
  onerror: (() => void) | null = null;

  constructor(public readonly url: string) {
    FakeWebSocket.instances.push(this);
  }

  send(data: string): void {
    this.sent.push(JSON.parse(data) as LiveViewCommand);
  }

  close(): void {
    this.readyState = 3;
    this.onclose?.();
  }

  deliver(message: LiveViewMessage): void {
    this.onmessage?.(new MessageEvent('message', { data: sentText(message) }));
  }
}

function socket(): FakeWebSocket {
  const instance = FakeWebSocket.instances.at(-1);
  if (instance === undefined) {
    throw new Error('No socket was opened.');
  }

  return instance;
}

const timing = (sessionSeconds: number): TowerSnapshotMessage => ({
  type: 'towerSnapshot',
  roomId: 'room-1',
  capturedAtUtc: '2026-08-16T12:00:00Z',
  sessionSeconds,
  ageSeconds: 0,
  drivers: [],
});

/** A connection already watching a room and following one driver, some way into the race. */
function watching(): { store: LiveStore; connection: LiveConnection } {
  const store = new LiveStore();
  const connection = new LiveConnection(store);

  connection.connect();
  socket().onopen?.();
  connection.watchRoom('room-1');
  connection.focusDrivers(['id:2']);
  socket().deliver(timing(10));

  return { store, connection };
}

describe('LiveConnection', () => {
  beforeEach(() => {
    FakeWebSocket.instances = [];
    vi.useFakeTimers();
    vi.stubGlobal('WebSocket', FakeWebSocket);
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  /** The hub keeps the room for a while, so a short outage is the same race. */
  it('keeps the race so far when the socket drops and comes back to the same room', () => {
    const { store, connection } = watching();
    const forgets = vi.spyOn(store, 'resetFocus');

    socket().close();
    vi.advanceTimersByTime(1000);
    socket().onopen?.();

    expect(forgets).not.toHaveBeenCalled();
    expect(store.getRace()?.at).toBe(10);

    connection.dispose();
  });

  it('replays the room and the focus once the socket is back', () => {
    const { connection } = watching();

    socket().close();
    vi.advanceTimersByTime(1000);
    socket().onopen?.();

    expect(socket().sent).toContainEqual({ type: 'watchRoom', roomId: 'room-1' });
    expect(socket().sent).toContainEqual({ type: 'focusDriver', driverKey: 'id:2' });

    connection.dispose();
  });

  /** A driver key only means something inside a room, so the one place that clears is still right. */
  it('forgets the race on a room switch', () => {
    const { store, connection } = watching();

    connection.watchRoom('room-2');

    expect(store.getRace()).toBeNull();

    connection.dispose();
  });

  /** A program that hangs doesn't close its connections. */
  it('goes to another hub when this one says nothing any more', () => {
    const { store, connection } = watching();
    const silent = socket();

    vi.advanceTimersByTime(SILENCE_MS - 1);
    silent.deliver(timing(11));
    vi.advanceTimersByTime(SILENCE_MS - 1);
    expect(FakeWebSocket.instances).toHaveLength(1);
    expect(store.isConnected()).toBe(true);

    vi.advanceTimersByTime(1);
    expect(store.isConnected()).toBe(false);
    vi.advanceTimersByTime(500);
    expect(FakeWebSocket.instances).toHaveLength(2);
    socket().onopen?.();
    expect(socket().sent).toContainEqual({ type: 'watchRoom', roomId: 'room-1' });

    // What it still had to say is not listened to.
    silent.deliver(timing(12));
    expect(store.getRace()?.at).toBe(11);

    connection.dispose();
    vi.advanceTimersByTime(10 * SILENCE_MS);
    expect(FakeWebSocket.instances).toHaveLength(2);
  });

  /** Down longer than the hub keeps a room, so the replayed `watchRoom` is refused. */
  it('keeps the race when the reconnect finds the room gone', () => {
    const { store, connection } = watching();

    socket().close();
    vi.advanceTimersByTime(1000);
    socket().onopen?.();
    socket().deliver({
      type: 'error',
      code: 'roomClosed',
      message: 'No such room.',
      roomId: 'room-1',
    });

    expect(store.getRace()?.at).toBe(10);

    connection.dispose();
  });

  describe('a session that is over', () => {
    const closed = (roomId: string): LiveViewMessage => ({
      type: 'error',
      code: 'roomClosed',
      message: 'The session has finished.',
      roomId,
    });
    const lapsOf = (driverKey: string): LiveViewMessage => ({
      type: 'lapHistory',
      roomId: 'room-1',
      driverKey,
      laps: [],
      truncated: false,
    });

    it('keeps the laps of every driver, and asks the hub for nothing more', () => {
      const { store, connection } = watching();
      const follows = vi.spyOn(store, 'setFollowedDrivers');
      connection.subscribeLapHistory('id:2');
      socket().deliver(lapsOf('id:2'));
      socket().deliver(closed('room-1'));
      const asked = socket().sent.length;

      connection.focusDrivers(['id:3']);
      connection.unsubscribeLapHistory('id:2');
      connection.subscribeLapHistory('id:3');

      expect(store.getLapHistories()).toHaveProperty('id:2');
      expect(follows).not.toHaveBeenCalled();
      expect(socket().sent).toHaveLength(asked);

      connection.dispose();
    });

    it('asks for the drivers of the next session', () => {
      const { store, connection } = watching();
      socket().deliver(closed('room-1'));

      connection.watchRoom('room-2');
      expect(store.getLastError()).toBeNull();
      connection.focusDrivers(['id:3']);

      expect(socket().sent.at(-1)).toEqual({ type: 'focusDriver', driverKey: 'id:3' });

      connection.dispose();
    });

    it('says nothing about a session that somebody has left', () => {
      const { store, connection } = watching();
      connection.watchRoom('room-2');

      socket().deliver(closed('room-1'));
      connection.focusDrivers(['id:3']);

      expect(store.getLastError()).toBeNull();
      expect(socket().sent.at(-1)).toEqual({ type: 'focusDriver', driverKey: 'id:3' });

      connection.dispose();
    });

    it('stays the reason, when the hub also refuses what was asked together with it', () => {
      const { store, connection } = watching();
      socket().deliver(closed('room-1'));
      socket().deliver({ type: 'error', code: 'notWatchingRoom', message: 'Pick a session.' });

      expect(store.getLastError()?.code).toBe('roomClosed');

      connection.dispose();
    });

    /** A replay keeps its room, also when the hub was away for longer than it keeps one. */
    it.each(['stayed open', 'came back'])(
      'follows a session that is back when the socket %s',
      (how) => {
        const { store, connection } = watching();
        socket().deliver(closed('room-1'));
        connection.focusDrivers(['id:3']);
        connection.subscribeLapHistory('id:3');

        if (how === 'came back') {
          socket().close();
          vi.advanceTimersByTime(1000);
          socket().onopen?.();
        }

        const before = socket().sent.length;
        socket().deliver({ type: 'roomList', rooms: [] });
        // Was still on its way when the session closed.
        socket().deliver(timing(20));
        expect(socket().sent).toHaveLength(before);
        expect(store.getLastError()?.code).toBe('roomClosed');

        socket().deliver({ type: 'roomList', rooms: [{ roomId: 'room-1' } as LiveRoomSummary] });
        expect(store.getLastError()).toBeNull();
        expect(socket().sent.slice(before)).toEqual([
          { type: 'watchRoom', roomId: 'room-1' },
          { type: 'focusDriver', driverKey: 'id:3' },
          { type: 'subscribeLapHistory', driverKey: 'id:3' },
        ]);

        connection.dispose();
      },
    );
  });

  /** Two charts can want the same driver's laps, and neither may end what the other still needs. */
  describe('lap history refcounting', () => {
    it('sends subscribeLapHistory only once when two owners subscribe the same driver', () => {
      const { connection } = watching();

      connection.subscribeLapHistory('id:3');
      connection.subscribeLapHistory('id:3');

      expect(
        socket().sent.filter(
          (command) => command.type === 'subscribeLapHistory' && command.driverKey === 'id:3',
        ),
      ).toHaveLength(1);

      connection.dispose();
    });

    it('does not unsubscribe while another owner still wants the same driver', () => {
      const { store, connection } = watching();
      const dropped = vi.spyOn(store, 'dropLapHistory');

      connection.subscribeLapHistory('id:3');
      connection.subscribeLapHistory('id:3');
      connection.unsubscribeLapHistory('id:3');

      expect(
        socket().sent.filter(
          (command) => command.type === 'unsubscribeLapHistory' && command.driverKey === 'id:3',
        ),
      ).toHaveLength(0);
      expect(dropped).not.toHaveBeenCalled();

      connection.dispose();
    });

    it('unsubscribes once every owner has let go', () => {
      const { store, connection } = watching();
      const dropped = vi.spyOn(store, 'dropLapHistory');

      connection.subscribeLapHistory('id:3');
      connection.subscribeLapHistory('id:3');
      connection.unsubscribeLapHistory('id:3');
      connection.unsubscribeLapHistory('id:3');

      expect(
        socket().sent.filter(
          (command) => command.type === 'unsubscribeLapHistory' && command.driverKey === 'id:3',
        ),
      ).toHaveLength(1);
      expect(dropped).toHaveBeenCalledWith('id:3');

      connection.dispose();
    });
  });
});
