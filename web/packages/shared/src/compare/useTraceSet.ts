import { useEffect, useMemo } from 'react';
import { loaderOf } from './DriverLoader';
import type { LapTrace, SimLaps, TraceSet } from './simLaps';
import type { StoredSessionData } from './storedSession';
import type { Track } from './track';
import { useLoader, type Traces } from './useLapTraces';

/** The set that an address names, or the first one. */
export const findSet = ({ sets, singles }: SimLaps, id: string | undefined): TraceSet =>
  [...sets, ...singles].find((set) => set.id === id) ?? sets[0]!;

/** A lap that is on screen, once it is there. */
interface ShownLap {
  /** Whose it is. Null while that is not known. */
  readonly of: StoredSessionData | null;
  readonly number: number | undefined;
  readonly trace: LapTrace | null;
  /** Reads that trace again. */
  readonly renew: Traces['renew'];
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
 * The lap with what was loaded of it. A lap that is still being driven can grow between the two, and then they are not of
 * the same samples. They are never put together, and the older one is read again.
 */
function useValues({ number, trace, renew }: ShownLap, loaded: Traces) {
  const values = number === undefined ? undefined : loaded.traces.get(number);
  const grown = trace === null || values == null ? 0 : values.sampleCount - trace.sampleCount;
  const renewOlder = grown > 0 ? renew : loaded.renew;

  useEffect(() => {
    if (grown !== 0) {
      renewOlder(number!);
    }
  }, [grown, renewOlder, number]);

  return useMemo(
    () =>
      trace === null || values == null || grown !== 0
        ? trace
        : {
            ...trace,
            values: { ...trace.values, ...values.values },
            calculated: [...trace.calculated, ...values.calculated],
          },
    [trace, values, grown],
  );
}

/** Both laps with everything that the set shows. What is still loading is not in their values. */
export function useTraceSet(set: TraceSet, track: Track, lap: ShownLap, reference: ShownLap) {
  const isSame = reference.of === lap.of;
  const own = useLapsOf(lap.of, set, track, lap.number, isSame ? reference.number : undefined);
  const others = useLapsOf(isSame ? null : reference.of, set, track, undefined, reference.number);
  const source = isSame ? own : others;
  const refusal = ({ number }: ShownLap, { refused }: typeof own) =>
    number === undefined ? undefined : refused.get(number);
  const failed = own.failed || others.failed;

  return {
    lap: useValues(lap, own),
    reference: useValues(reference, source),
    /** Whether it can help to try again. */
    failed,
    problem: failed
      ? 'These traces could not be loaded.'
      : (refusal(lap, own) ?? refusal(reference, source) ?? null),
    retry: () => {
      own.retry();
      others.retry();
    },
  };
}
