import { useCallback, useEffect, useMemo, useSyncExternalStore } from 'react';
import type { LapSource } from './DriverLoader';
import { LapLoader, NOTHING_LOADED, type Extent, type LoadedLaps } from './LapLoader';
import type { TraceReader } from './simLaps';
import type { Track } from './track';

interface Wanted {
  readonly lap: number | undefined;
  readonly reference?: number | undefined;
  /** Only the first of these that has a trace, instead of the two above. */
  readonly firstOf?: readonly number[] | undefined;
}

interface Source extends Wanted {
  /** Null while there is no session to load from. */
  readonly recordingId: string | null;
  /** The laps that have telemetry. */
  readonly recorded: readonly number[];
  readonly sim: TraceReader;
  readonly track: Track;
  readonly extent: Extent;
}

type Traces = LoadedLaps & { readonly retry: () => void };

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
export function useLoader(loader: LapSource | null, { lap, reference, firstOf }: Wanted): Traces {
  const load = useCallback(
    () =>
      firstOf === undefined
        ? loader?.want([lap, reference].filter((number) => number !== undefined))
        : loader?.wantFirstOf(firstOf),
    [loader, lap, reference, firstOf],
  );

  useEffect(() => () => loader?.stop(), [loader]);
  useEffect(load, [load]);

  return {
    ...useSyncExternalStore(loader?.subscribe ?? never, loader?.current ?? nothing),
    retry: load,
  };
}
