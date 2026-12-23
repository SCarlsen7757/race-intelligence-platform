import { useCallback, useEffect, useMemo, useSyncExternalStore } from 'react';
import { LapLoader, NOTHING_LOADED, type LoadedLaps } from './LapLoader';
import type { SimLaps } from './simLaps';
import type { Track } from './track';

interface Source {
  /** Null while there is no session to load from. */
  readonly sessionId: string | null;
  /** The laps that have telemetry. */
  readonly recorded: readonly number[];
  readonly sim: SimLaps;
  readonly track: Track;
  /** Load every lap, and not only the wanted ones. */
  readonly everything: boolean;
  readonly lap: number | undefined;
  readonly reference?: number | undefined;
}

const never = () => () => {};
const nothing = () => NOTHING_LOADED;

/** The laps of one session, as they arrive. */
export function useLapTraces(source: Source): LoadedLaps & { readonly retry: () => void } {
  const { sessionId, recorded, sim, track, everything, lap, reference } = source;
  const loader = useMemo(
    () => (sessionId === null ? null : new LapLoader(sessionId, recorded, sim, track, everything)),
    [sessionId, recorded, sim, track, everything],
  );
  const load = useCallback(
    () => loader?.want([lap, reference].filter((number) => number !== undefined)),
    [loader, lap, reference],
  );

  useEffect(() => () => loader?.stop(), [loader]);
  useEffect(load, [load]);

  return {
    ...useSyncExternalStore(loader?.subscribe ?? never, loader?.current ?? nothing),
    retry: load,
  };
}
