import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MOST_READING_MS } from './afterPaint';
import type {
  CarFrameMessage,
  LapHistoryMessage,
  LiveDataTier,
  TowerRow,
  TowerSnapshotMessage,
} from './contracts';
import { LiveStore } from './store';

const tower: TowerSnapshotMessage = {
  type: 'towerSnapshot',
  roomId: 'room',
  capturedAtUtc: '2026-08-16T12:00:00Z',
  sessionSeconds: 0,
  drivers: [],
};

function lapHistory(driverKey: string, laps: number[]): LapHistoryMessage {
  return {
    type: 'lapHistory',
    roomId: 'room',
    driverKey,
    truncated: false,
    laps: laps.map((lapNumber) => ({
      lapNumber,
      lapTimeMs: 90_000,
      sectorMs: [],
      valid: true,
    })),
  };
}

/** What waits for the drawing before is told when the tab is shown again. */
const showTab = () => document.dispatchEvent(new Event('visibilitychange'));

describe('LiveStore', () => {
  it('takes back that a driver has no telemetry when some of it comes', () => {
    const store = new LiveStore();
    const frame = (driverKey: string): CarFrameMessage => ({
      type: 'carFrame',
      roomId: 'room',
      driverKey,
      capturedAtUtc: '2026-08-16T12:00:00Z',
      sessionSeconds: 0,
      rate: 'Fast',
      payload: {},
    });
    store.setFollowedDrivers(['1', '2']);
    store.apply({ type: 'error', code: 'noTelemetryForDriver', message: 'none', driverKey: '2' });

    store.apply(frame('1'));
    expect(store.getLastError()).not.toBeNull();
    store.apply(frame('2'));
    expect(store.getLastError()).toBeNull();
  });

  it('notifies subscribers for the slow-changing streams', () => {
    const store = new LiveStore();
    const listener = vi.fn();
    store.subscribe(listener);

    store.apply({ type: 'roomList', rooms: [] });
    store.apply({ type: 'error', code: 'roomClosed', message: 'gone' });
    store.apply(tower);
    showTab();

    expect(listener).toHaveBeenCalledTimes(3);
  });

  it('reports connection changes once per transition', () => {
    const store = new LiveStore();
    const listener = vi.fn();
    store.subscribe(listener);

    store.setConnected(true);
    store.setConnected(true);

    expect(listener).toHaveBeenCalledTimes(1);
    expect(store.isConnected()).toBe(true);
  });

  it('stops notifying after unsubscribe', () => {
    const store = new LiveStore();
    const listener = vi.fn();
    const unsubscribe = store.subscribe(listener);

    unsubscribe();
    store.apply(tower);
    showTab();

    expect(listener).not.toHaveBeenCalled();
  });

  /** Several rows can be expanded at once, so history is kept per driver rather than per view. */
  it('keeps a separate lap history for each driver', () => {
    const store = new LiveStore();

    store.apply(lapHistory('id:1', [1, 2]));
    store.apply(lapHistory('id:9', [1]));

    expect(store.getLapHistories()['id:1']?.laps).toHaveLength(2);
    expect(store.getLapHistories()['id:9']?.laps).toHaveLength(1);
  });

  /**
   * The map has to change identity when it changes content, or `useSyncExternalStore` will
   * compare the snapshot to itself and never re-render an expanded row.
   */
  it('replaces the history map rather than mutating it', () => {
    const store = new LiveStore();
    store.apply(lapHistory('id:1', [1]));
    const first = store.getLapHistories();

    store.apply(lapHistory('id:1', [1, 2]));

    expect(store.getLapHistories()).not.toBe(first);
    expect(first['id:1']?.laps).toHaveLength(1);
  });

  /** Following each other round and round would hang the page. */
  it('keeps no way back between two rooms', () => {
    const store = new LiveStore();
    store.apply({ type: 'roomMoved', roomId: 'a', movedTo: 'b' });
    store.apply({ type: 'roomMoved', roomId: 'b', movedTo: 'a' });

    expect(store.getMoved()).toEqual({ b: 'a' });
  });

  it('forgets one driver on collapse and all of them on leaving the room', () => {
    const store = new LiveStore();
    store.apply(lapHistory('id:1', [1]));
    store.apply(lapHistory('id:9', [1]));

    store.dropLapHistory('id:1');
    expect(Object.keys(store.getLapHistories())).toEqual(['id:9']);

    store.resetLapHistory();
    expect(store.getLapHistories()).toEqual({});
  });
});

/** A slow device needs longer to draw the page than it takes for the next message to come. */
describe('what comes while the page is drawn', () => {
  const at = (sessionSeconds: number) => ({ ...tower, sessionSeconds });

  /** The time of the timing that was there each time the listeners were told. */
  function watched() {
    const store = new LiveStore();
    const drawn: (number | undefined)[] = [];
    store.subscribe(() => drawn.push(store.getTower()?.sessionSeconds));
    return { store, drawn };
  }

  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it('is taken in at once, and drawn once', () => {
    const { store, drawn } = watched();
    store.apply(at(1));
    expect(drawn).toEqual([1]);

    store.apply(at(2));
    store.apply(lapHistory('id:1', [1]));
    store.apply(at(3));
    expect(store.getRace()?.at).toBe(3);
    expect(drawn).toEqual([1]);

    vi.advanceTimersByTime(100);
    expect(drawn).toEqual([1, 3]);

    store.apply(at(4));
    expect(drawn).toEqual([1, 3, 4]);
  });

  /** One after another from the next frame on, on a device that needs this long for each. */
  function waiting(count: number, eachMs: number, read: (n: number) => void) {
    let now = performance.now();
    vi.spyOn(performance, 'now').mockImplementation(() => now);
    vi.advanceTimersToNextFrame();
    const next = (n: number) => {
      read(n);
      now += eachMs;
      if (n < count) {
        setTimeout(() => next(n + 1));
      }
    };
    setTimeout(() => next(1));
    vi.advanceTimersByTime(100);
  }

  /** Otherwise each drawing is of the oldest of them, and there are more every time. */
  it('is not drawn before all that waits is read', () => {
    const { store, drawn } = watched();
    store.apply(at(1));
    waiting(8, 60, (n) => store.apply(at(1 + n)));

    expect(drawn).toEqual([1, 9]);
  });

  it('is drawn some time, also when there is no end to it', () => {
    const { store, drawn } = watched();
    store.apply(at(1));
    waiting(40, MOST_READING_MS / 10, (n) => store.apply(at(1 + n)));

    expect(drawn.length).toBeGreaterThan(2);
    expect(drawn.length).toBeLessThan(7);
  });

  it('does not hold back what is said about the connection', () => {
    const { store, drawn } = watched();
    store.apply(at(1));
    store.apply(at(2));

    store.setConnected(true);
    expect(drawn).toEqual([1, 2]);

    // The timing went with it.
    vi.advanceTimersByTime(100);
    expect(drawn).toEqual([1, 2]);
  });

  /** A hidden tab has no frames, but the right driver has to be followed there too. */
  it('is drawn once a second in a hidden tab, and at once when it is shown', () => {
    const { store, drawn } = watched();
    const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
    const frame = vi.spyOn(window, 'requestAnimationFrame').mockReturnValue(0);

    for (let tenths = 0; tenths <= 25; tenths++) {
      store.apply(at(tenths));
      vi.advanceTimersByTime(100);
    }
    expect(drawn).toEqual([0, 10, 20]);

    hidden.mockReturnValue(false);
    showTab();
    expect(drawn).toEqual([0, 10, 20, 25]);
    expect(frame).toHaveBeenCalled();
  });

  it('says at once who has telemetry now, or the first of it would be missed', () => {
    const { store, drawn } = watched();
    const of = (sessionSeconds: number, ...tiers: LiveDataTier[]) => ({
      ...at(sessionSeconds),
      drivers: tiers.map(
        (tier, i) =>
          ({
            driverKey: `${i}`,
            tier,
            currentSectorMs: [],
            previousSectorMs: [],
            bestSectorMs: [],
          }) as unknown as TowerRow,
      ),
    });
    store.apply(of(1, 'Observed', 'Self'));
    store.apply(of(2, 'Observed', 'Self'));
    expect(drawn).toEqual([1]);

    store.apply(of(3, 'Self', 'Self'));
    expect(drawn).toEqual([1, 3]);

    // Only another order.
    const { drivers, ...rest } = of(4, 'Self', 'Self');
    store.apply({ ...rest, drivers: drivers.toReversed() });
    expect(drawn).toEqual([1, 3]);

    // The same cars in another room have to be asked for again.
    store.apply({ ...of(5, 'Self', 'Self'), roomId: 'another' });
    expect(drawn).toEqual([1, 3, 5]);
  });

  it('is old by when it came, and not by when it was drawn', () => {
    const { store, drawn } = watched();
    const old: boolean[] = [];
    store.subscribe(() => old.push(store.isSilent()));
    const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
    vi.spyOn(window, 'requestAnimationFrame').mockReturnValue(0);
    expect(store.isSilent()).toBe(false);
    store.apply(at(1));
    vi.advanceTimersByTime(500);
    store.apply(at(2));
    vi.advanceTimersByTime(2990);
    expect(store.isSilent()).toBe(false);
    expect(drawn).toEqual([1]);

    vi.advanceTimersByTime(15);
    hidden.mockReturnValue(false);
    showTab();
    expect([drawn, old]).toEqual([
      [1, 2],
      [false, true],
    ]);

    // The hub sends the last one again to who comes back to the room.
    store.apply(at(2));
    expect(store.isSilent()).toBe(true);
    // The page still draws that it is old.
    store.apply(at(3));
    expect(store.isSilent()).toBe(false);
    expect(drawn.at(-1)).toBe(3);
  });
});
