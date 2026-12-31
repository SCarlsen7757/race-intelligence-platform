import { useMemo } from 'react';
import { loaderOf } from './DriverLoader';
import type { LapTrace, SimLaps, TraceSet } from './simLaps';
import type { StoredSessionData } from './storedSession';
import { reloadPage } from './reloadPage';
import type { Track } from './track';
import { useLoader } from './useLapTraces';

/** The set that an address names, or the first one. */
export const findSet = ({ sets, singles }: SimLaps, id: string | undefined): TraceSet =>
  [...sets, ...singles].find((set) => set.id === id) ?? sets[0]!;

/** A lap that is on screen, once it is there. */
interface ShownLap {
  /** Whose it is. Null while that is not known. */
  readonly of: StoredSessionData | null;
  readonly number: number | undefined;
  readonly trace: LapTrace | null;
}

/** Laps with the values of the set, and only those. They are kept for as long as the set is shown. */
function useLapsOf(
  data: StoredSessionData | null,
  { reader }: TraceSet,
  track: Track,
  lap: number | undefined,
  reference: number | undefined,
) {
  const loader = useMemo(
    () => (data === null || reader === null ? null : loaderOf(data, reader, track, 'untimed')),
    [data, reader, track],
  );

  return useLoader(loader, { lap, reference });
}

/**
 * The lap with what was loaded of it. A lap that is still being driven can grow between the two. They are not of the same
 * samples then, and are never put together.
 */
function useValues({ number, trace }: ShownLap, traces: ReadonlyMap<number, LapTrace | null>) {
  const values = number === undefined ? undefined : traces.get(number);
  const hasGrown = trace !== null && values != null && values.sampleCount !== trace.sampleCount;

  const together = useMemo(
    () =>
      trace === null || values == null || hasGrown
        ? trace
        : {
            ...trace,
            values: { ...trace.values, ...values.values },
            calculated: [...trace.calculated, ...values.calculated],
          },
    [trace, values, hasGrown],
  );

  return { together, hasGrown };
}

/** Both laps with everything that the set shows. What is still loading is not in their values. */
export function useTraceSet(set: TraceSet, track: Track, lap: ShownLap, reference: ShownLap) {
  const isSame = reference.of === lap.of;
  const own = useLapsOf(lap.of, set, track, lap.number, isSame ? reference.number : undefined);
  const others = useLapsOf(isSame ? null : reference.of, set, track, undefined, reference.number);
  const source = isSame ? own : others;
  const refusal = ({ number }: ShownLap, { refused }: typeof own) =>
    number === undefined ? undefined : refused.get(number);
  const lapValues = useValues(lap, own.traces);
  const referenceValues = useValues(reference, source.traces);
  const hasGrown = lapValues.hasGrown || referenceValues.hasGrown;
  const failed = own.failed || others.failed || hasGrown;

  return {
    lap: lapValues.together,
    reference: referenceValues.together,
    /** Whether it can help to try again. */
    failed,
    problem: hasGrown
      ? 'More of this lap has been driven since it was loaded. Try again to load all of it.'
      : failed
        ? 'These traces could not be loaded.'
        : (refusal(lap, own) ?? refusal(reference, source) ?? null),
    retry: () => {
      if (hasGrown) {
        reloadPage();
        return;
      }

      own.retry();
      others.retry();
    },
  };
}
