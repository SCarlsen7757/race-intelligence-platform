import { useStoreSlice, useLive } from '@race-intelligence/shared/live/useLive.ts';
import type { Happening } from '@race-intelligence/shared/race/RaceBook.ts';
import { useCallback } from 'react';
import type { CarSamples } from '../car/CarHistory';
import { RaceRoomStore, type LapSummary, type SlowSnapshot } from './store';

// A stable empty reference: useSyncExternalStore compares snapshots by identity, and a fresh [] per
// read would look like a change on every emit and loop.
const EMPTY_LAP_SUMMARIES: readonly LapSummary[] = [];
const NOTHING: readonly Happening[] = [];

/** The live store, as the RaceRoom app's own. */
export function useRaceRoomStore(): RaceRoomStore {
  const { store } = useLive();
  if (!(store instanceof RaceRoomStore)) {
    throw new Error('RaceRoom panels must be used inside a LiveProvider holding a RaceRoomStore.');
  }

  return store;
}

/**
 * The latest slow-channel frame for one focused driver, at roughly 1 Hz.
 *
 * Per driver for the same reason lap history is: two cars can be compared at once, and a single
 * slot would have both damage panels showing whichever frame arrived last.
 */
export function useSlowFrame(driverKey: string): SlowSnapshot | null {
  const store = useRaceRoomStore();
  const read = useCallback(() => store.getSlowFrames()[driverKey] ?? null, [store, driverKey]);

  return useStoreSlice(store, read);
}

/** One car since it was first followed. There is a new object for each sample. */
export function useCar(driverKey: string): CarSamples {
  const store = useRaceRoomStore();
  const read = useCallback(() => store.carFor(driverKey).samples, [store, driverKey]);

  return useStoreSlice(store, read);
}

/**
 * One driver's per-lap derived numbers — fuel used, lap time, validity.
 *
 * React state rather than a ring, and that is the line this whole store draws: these change once a
 * lap, which is exactly what React is cheap for.
 */
export function useLapSummaries(driverKey: string): readonly LapSummary[] {
  const store = useRaceRoomStore();
  const read = useCallback(
    () => store.getLapSummaries()[driverKey] ?? EMPTY_LAP_SUMMARIES,
    [store, driverKey],
  );

  return useStoreSlice(store, read);
}

/** What the timing does not know has happened to one driver, oldest first. */
export function useHappenings(driverKey: string): readonly Happening[] {
  const store = useRaceRoomStore();
  const read = useCallback(() => store.getHappenings()[driverKey] ?? NOTHING, [store, driverKey]);

  return useStoreSlice(store, read);
}
