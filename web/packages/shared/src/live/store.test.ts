import { describe, expect, it, vi } from 'vitest';
import type { CarFrameMessage, LapHistoryMessage, TowerSnapshotMessage } from './contracts';
import { LiveStore } from './store';

const tower: TowerSnapshotMessage = {
  type: 'towerSnapshot',
  roomId: 'room',
  capturedAtUtc: '2026-08-16T12:00:00Z',
  sessionSeconds: 0,
  ageSeconds: 0,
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
