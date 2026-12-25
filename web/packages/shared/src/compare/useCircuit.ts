import { useEffect, useMemo, useState } from 'react';
import type { MappedLap, Outline, SimLaps, TraceReader } from './simLaps';
import type { Track } from './track';
import { useLapTraces } from './useLapTraces';

/** For when there is nothing to read. */
const NO_CHANNELS: TraceReader = {
  channels: [],
  read: () => ({ time: [], fraction: [], lines: {}, steps: {} }),
};

export interface Circuit {
  /** Null while it is loading, or when it will not come. */
  readonly outline: Outline | null;
  /** Nobody has been recorded there with positions. */
  readonly missing: boolean;
  readonly failed: boolean;
  readonly retry: () => void;
}

/** Where the circuit of a session goes, from a lap that was driven there. */
export function useCircuit({ map }: SimLaps, track: Track, recordingId: string): Circuit {
  const [answer, setAnswer] = useState<{ of: string; lap: MappedLap | null | 'failed' } | null>(
    null,
  );
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (map === undefined) {
      return;
    }

    const controller = new AbortController();
    map.find(recordingId, controller.signal).then(
      (lap) => setAnswer({ of: recordingId, lap }),
      () => {
        if (!controller.signal.aborted) {
          setAnswer({ of: recordingId, lap: 'failed' });
        }
      },
    );

    return () => controller.abort();
  }, [map, recordingId, attempt]);

  const found = answer?.of === recordingId ? answer.lap : undefined;
  const lap = found === 'failed' ? undefined : found;
  const number = lap?.lapNumber;
  const recorded = useMemo(() => (number === undefined ? [] : [number]), [number]);
  const { traces, refused, failed, retry } = useLapTraces({
    recordingId: lap?.recordingId ?? null,
    recorded,
    sim: map?.reader ?? NO_CHANNELS,
    track,
    extent: 'untimed',
    lap: number,
  });
  const trace = number === undefined ? undefined : traces.get(number);

  return {
    outline: useMemo(() => (trace == null ? null : map!.outline(trace)), [map, trace]),
    missing: map === undefined || lap === null || trace === null,
    failed: found === 'failed' || failed || refused.size > 0,
    retry: () => {
      // A lap that was refused can be gone, and then there may be another.
      if (found === 'failed' || refused.size > 0) {
        setAnswer(null);
        setAttempt(attempt + 1);
      } else {
        retry();
      }
    },
  };
}
