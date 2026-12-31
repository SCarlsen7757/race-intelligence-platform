import { useCallback, useEffect, useMemo, useSyncExternalStore } from 'react';
import type { LapSource } from './DriverLoader';
import { LapLoader, NOTHING_LOADED, type Extent, type LoadedLaps, type Wanted } from './LapLoader';
import type { TraceReader } from './simLaps';
import type { Track } from './track';

interface Shown extends Pick<Wanted, 'firstOf' | 'others'> {
  readonly lap?: number | undefined;
  readonly reference?: number | undefined;
}

interface Source extends Shown {
  /** Null while there is no session to load from. */
  readonly recordingId: string | null;
  /** The laps that have telemetry. */
  readonly recorded: readonly number[];
  readonly sim: TraceReader;
  readonly track: Track;
  readonly extent: Extent;
}

export type Traces = LoadedLaps & {
  readonly retry: () => void;
  /** For a lap that has grown. */
  readonly renew: (lap: number) => void;
};

const never = () => () => {};
const nothing = () => NOTHING_LOADED;

/** The laps of one recording, as they arrive. */
export function useLapTraces(source: Source): Traces {
  const { recordingId, recorded, sim, track, extent } = source;
  const loader = useMemo(
    () => (recordingId === null ? null : new LapLoader(recordingId, recorded, sim, track, extent)),
    [recordingId, recorded, sim, track, extent],
  );

  return useLoader(loader, source);
}

/** The same from a loader that somebody else keeps. It only loads while this is on screen. */
export function useLoader(
  loader: LapSource | null,
  { lap, reference, firstOf, others }: Shown,
): Traces {
  const load = useCallback(
    () =>
      loader?.want({
        laps: [lap, reference].filter((number) => number !== undefined),
        firstOf,
        others,
      }),
    [loader, lap, reference, firstOf, others],
  );

  const renew = useCallback((lap: number) => loader?.renew(lap), [loader]);

  useEffect(() => () => loader?.stop(), [loader]);
  useEffect(load, [load]);

  return {
    ...useSyncExternalStore(loader?.subscribe ?? never, loader?.current ?? nothing),
    retry: load,
    renew,
  };
}
