import { describe, expect, it, vi } from 'vitest';
import { pedalFrame } from '../testing/traceStore';
import type { LapHistoryMessage, TowerRow, TowerSnapshotMessage } from './contracts';
import { LAP_FEED_CAPACITY, LiveStore } from './store';

/**
 * A store already following the drivers a test is about to push frames for.
 *
 * The store refuses frames for anyone the connection has not subscribed to — that is what keeps a
 * dropped driver's rings from being resurrected by a frame still in flight — so every test that
 * feeds it has to say who is being followed first.
 */
function following(driverKeys: string[], now?: () => number): LiveStore {
  const store = new LiveStore(now);
  store.setFollowedDrivers(driverKeys);

  return store;
}

const tower: TowerSnapshotMessage = {
  type: 'towerSnapshot',
  roomId: 'room',
  capturedAtUtc: '2026-08-16T12:00:00Z',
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

function towerRow(driverKey: string, overrides: Partial<TowerRow> = {}): TowerRow {
  return {
    driverKey,
    displayName: driverKey,
    currentSectorMs: [],
    previousSectorMs: [],
    bestSectorMs: [],
    pitLaneState: -1,
    pitStopStatus: -1,
    finishStatus: 0,
    tier: 'Self',
    ...overrides,
  };
}

describe('LiveStore', () => {
  /** Two streams, two announcements — still one each, not one per frame of either. */
  it('notifies once per driver when a second joins the comparison mid-stream', () => {
    const store = following(['id:2', 'id:9']);
    const listener = vi.fn();
    store.subscribe(listener);

    for (let i = 0; i < 50; i++) {
      store.apply(pedalFrame('id:2'));
      store.apply(pedalFrame('id:9'));
    }

    expect(listener).toHaveBeenCalledTimes(2);
    expect(store.getFocusReadyKeys()).toEqual(new Set(['id:2', 'id:9']));
  });

  /** The click acknowledgement: subscribed is not the same as streaming, and the panel must know. */
  it('reports a driver as ready only once a frame has actually arrived', () => {
    const store = following(['id:2']);

    expect(store.getFocusReadyKeys().has('id:2')).toBe(false);

    store.apply(pedalFrame('id:2'));

    expect(store.getFocusReadyKeys().has('id:2')).toBe(true);
  });

  /** A stream that has stopped is not one whose panel should still read as live. */
  it('stops reporting a driver as ready when the stream is interrupted, and again when it resumes', () => {
    const store = following(['id:2']);
    store.apply(pedalFrame('id:2'));

    store.interruptFocus();
    expect(store.getFocusReadyKeys().has('id:2')).toBe(false);

    store.apply(pedalFrame('id:2'));
    expect(store.getFocusReadyKeys().has('id:2')).toBe(true);
  });

  it('drops readiness for a driver that went away, and keeps it for the one that stayed', () => {
    const store = following(['id:2', 'id:9']);
    store.apply(pedalFrame('id:2'));
    store.apply(pedalFrame('id:9'));

    store.setFollowedDrivers(['id:9']);

    expect(store.getFocusReadyKeys()).toEqual(new Set(['id:9']));
  });

  it('notifies subscribers for the slow-changing streams', () => {
    const store = new LiveStore();
    const listener = vi.fn();
    store.subscribe(listener);

    store.apply(tower);
    store.apply({ type: 'roomList', rooms: [] });
    store.apply({ type: 'error', code: 'unknownRoom', message: 'gone' });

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

describe('LiveStore lap feed', () => {
  /**
   * The join-mid-session case: a driver already many laps in must not dump their whole history
   * into the feed the moment they're subscribed. Mirrors how `recordEvents` seeds.
   */
  it('seeds silently on the first message for a driver', () => {
    const store = new LiveStore();

    store.apply(lapHistory('id:1', [1, 2, 3]));

    expect(store.getLapFeed()).toEqual([]);
  });

  it('emits only laps newer than the last seen, in lap-number order', () => {
    const store = new LiveStore();

    store.apply(lapHistory('id:1', [1, 2])); // seeds, emits nothing
    store.apply(lapHistory('id:1', [1, 2, 3, 4])); // the full snapshot, replayed

    expect(store.getLapFeed().map((entry) => entry.lapNumber)).toEqual([3, 4]);
  });

  it("resolves the driver's display name from the tower snapshot", () => {
    const store = new LiveStore();
    store.apply({
      type: 'towerSnapshot',
      roomId: 'room',
      capturedAtUtc: '2026-08-16T12:00:00Z',
      drivers: [towerRow('id:1', { displayName: 'Driver One' })],
    });

    store.apply(lapHistory('id:1', [1]));
    store.apply(lapHistory('id:1', [1, 2]));

    expect(store.getLapFeed()[0]?.displayName).toBe('Driver One');
  });

  it('falls back to the driver key when the tower has not named the driver', () => {
    const store = new LiveStore();

    store.apply(lapHistory('id:1', [1]));
    store.apply(lapHistory('id:1', [1, 2]));

    expect(store.getLapFeed()[0]?.displayName).toBe('id:1');
  });

  it('keeps only the most recent LAP_FEED_CAPACITY rows', () => {
    const store = new LiveStore();
    const lapNumbers = Array.from({ length: LAP_FEED_CAPACITY + 5 }, (_, i) => i + 1);

    store.apply(lapHistory('id:1', [])); // seeds from an empty snapshot, emits nothing
    store.apply(lapHistory('id:1', lapNumbers));

    const feed = store.getLapFeed();
    expect(feed).toHaveLength(LAP_FEED_CAPACITY);
    expect(feed[0]?.lapNumber).toBe(6);
    expect(feed.at(-1)?.lapNumber).toBe(LAP_FEED_CAPACITY + 5);
  });

  /**
   * `dropLapHistory` runs whenever a subscriber lets go — a collapsed row, or the feed panel's own
   * roster diff — and must not forget where the feed left off. Otherwise a lap completed between an
   * unsubscribe and a later resubscribe would either be lost or, worse, re-announced.
   */
  it('keeps the high-water mark across dropLapHistory, so a later lap is not lost or repeated', () => {
    const store = new LiveStore();

    store.apply(lapHistory('id:1', [1])); // seeds
    store.apply(lapHistory('id:1', [1, 2])); // emits lap 2
    store.dropLapHistory('id:1');
    store.apply(lapHistory('id:1', [1, 2, 3])); // resubscribed later, one more lap in

    expect(store.getLapFeed().map((entry) => entry.lapNumber)).toEqual([2, 3]);
  });

  /** A driver key stops meaning anything on a room switch, same as every other per-room state. */
  it('resets on leaving the room, including the high-water marks', () => {
    const store = new LiveStore();

    store.apply(lapHistory('id:1', [1]));
    store.apply(lapHistory('id:1', [1, 2]));
    store.resetLapHistory();

    expect(store.getLapFeed()).toEqual([]);

    // Laps 1-2 were already fed before the reset. If the high-water mark survived, this would be
    // silently skipped as "already seen" instead of being treated as a fresh seed.
    store.apply(lapHistory('id:1', [1, 2]));
    expect(store.getLapFeed()).toEqual([]);
  });
});

describe('LiveStore race timeline', () => {
  it('derives gap to leader by summing the gaps ahead down the order', () => {
    const store = new LiveStore(() => 0);

    store.apply({
      ...tower,
      drivers: [
        towerRow('id:1', { position: 1, gapToCarAheadMs: null }),
        towerRow('id:2', { position: 2, gapToCarAheadMs: 1_500 }),
        towerRow('id:3', { position: 3, gapToCarAheadMs: 2_500 }),
      ],
    });

    expect(store.raceTracesFor('id:1').gapToLeaderSeconds.last()).toBe(0);
    expect(store.raceTracesFor('id:2').gapToLeaderSeconds.last()).toBeCloseTo(1.5, 5);
    // Four seconds back, not two and a half: the sum walks down the order.
    expect(store.raceTracesFor('id:3').gapToLeaderSeconds.last()).toBeCloseTo(4, 5);
  });

  it('breaks the gap chain rather than guessing past a missing link', () => {
    const store = new LiveStore(() => 0);

    store.apply({
      ...tower,
      drivers: [
        towerRow('id:1', { position: 1, gapToCarAheadMs: null }),
        towerRow('id:2', { position: 2, gapToCarAheadMs: null }),
        towerRow('id:3', { position: 3, gapToCarAheadMs: 2_000 }),
      ],
    });

    // Everyone behind an unreported gap is an unknown distance back, and a hole is the honest
    // drawing of that.
    expect(store.raceTracesFor('id:2').gapToLeaderSeconds.last()).toBeNaN();
    expect(store.raceTracesFor('id:3').gapToLeaderSeconds.last()).toBeNaN();
  });

  it('decimates the race rings by elapsed time, not by snapshot count', () => {
    const clock = { now: 0 };
    const store = new LiveStore(() => clock.now);
    const snapshot = { ...tower, drivers: [towerRow('id:1', { position: 1 })] };

    store.apply(snapshot);
    for (let i = 0; i < 9; i++) {
      clock.now += 100;
      store.apply(snapshot);
    }

    // Ten snapshots inside one second is one sample. A race lasts hours and the tower arrives ten
    // times a second; without this the ring would hold four minutes of it.
    expect(store.raceTracesFor('id:1').position.length).toBe(1);
  });

  it("retains a departed driver's race history after later snapshots", () => {
    const clock = { now: 0 };
    const store = new LiveStore(() => clock.now);

    store.apply({
      ...tower,
      drivers: [
        towerRow('id:1', { position: 1 }),
        towerRow('id:2', { position: 2, gapToCarAheadMs: 1_500 }),
      ],
    });

    clock.now = 1_000;
    store.apply({ ...tower, drivers: [towerRow('id:1', { position: 1 })] });

    const departed = store.raceTracesFor('id:2');
    expect([...departed.position.toArray()]).toEqual([2]);
    expect([...departed.gapToLeaderSeconds.toArray()]).toEqual([1.5]);
  });
});
