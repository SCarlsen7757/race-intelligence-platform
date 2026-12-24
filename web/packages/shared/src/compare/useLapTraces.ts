import { useCallback, useEffect, useMemo, useSyncExternalStore } from 'react';
import { LapLoader, NOTHING_LOADED, type Extent, type LoadedLaps } from './LapLoader';
import type { TraceReader } from './simLaps';
import type { Track } from './track';

interface Source {
  /** Null while there is no session to load from. */
  readonly sessionId: string | null;
  /** The laps that have telemetry. */
  readonly recorded: readonly number[];
  readonly sim: TraceReader;
  readonly track: Track;
  readonly extent: Extent;
  readonly lap: number | undefined;
  readonly reference?: number | undefined;
  /** Only the first of these that has a trace, instead of the two above. */
  readonly firstOf?: readonly number[] | undefined;
}

const never = () => () => {};
const nothing = () => NOTHING_LOADED;

/** The laps of one session, as they arrive. */
export function useLapTraces(source: Source): LoadedLaps & { readonly retry: () => void } {
  const { sessionId, recorded, sim, track, extent, lap, reference, firstOf } = source;
  const loader = useMemo(
    () => (sessionId === null ? null : new LapLoader(sessionId, recorded, sim, track, extent)),
    [sessionId, recorded, sim, track, extent],
  );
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
