import { useMemo } from 'react';
import type { LapTrace, SimLaps, TraceReader, TraceSet } from './simLaps';
import type { Track } from './track';
import { useLapTraces } from './useLapTraces';

/** The set that an address names, or the first one. */
export const findSet = ({ sets, singles }: SimLaps, id: string | undefined): TraceSet =>
  [...sets, ...singles].find((set) => set.id === id) ?? sets[0]!;

/** A lap that is on screen, once it is there. */
export interface ShownLap {
  /** The one that has it. Null while that is not known. */
  readonly recordingId: string | null;
  readonly number: number | undefined;
  readonly trace: LapTrace | null;
}

/** For when there is nothing to read. */
export const NO_CHANNELS: TraceReader = {
  channels: [],
  read: () => ({ time: [], fraction: [], lines: {}, steps: {} }),
};

/** One lap with the values of the set. Only those are loaded, and only for this lap. */
function useValues(set: TraceSet, track: Track, { recordingId, number, trace }: ShownLap) {
  const recorded = useMemo(() => (number === undefined ? [] : [number]), [number]);
  const { traces, refused, failed, retry } = useLapTraces({
    recordingId: set.reader === null ? null : recordingId,
    recorded,
    sim: set.reader ?? NO_CHANNELS,
    track,
    extent: 'untimed',
    lap: number,
  });
  const values = number === undefined ? undefined : traces.get(number);

  return {
    trace: useMemo(
      () =>
        trace === null || values == null
          ? trace
          : {
              ...trace,
              values: { ...trace.values, ...values.values },
              calculated: [...trace.calculated, ...values.calculated],
            },
      [trace, values],
    ),
    refusal: number === undefined ? undefined : refused.get(number),
    failed,
    retry,
  };
}

/** Both laps with everything that the set shows. What is still loading is not in their values. */
export function useTraceSet(set: TraceSet, track: Track, lap: ShownLap, reference: ShownLap) {
  const own = useValues(set, track, lap);
  const other = useValues(set, track, reference);

  return {
    lap: own.trace,
    reference: other.trace,
    /** Whether it can help to try again. */
    failed: own.failed || other.failed,
    problem:
      own.failed || other.failed
        ? 'These traces could not be loaded.'
        : (own.refusal ?? other.refusal ?? null),
    retry: () => {
      own.retry();
      other.retry();
    },
  };
}
