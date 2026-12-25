import { useEffect, useState } from 'react';
import { fetchLapsTelemetry, ReadApiError } from '../history/client';
import type { StoredLapSamples } from '../history/contracts';

export interface LapSamplesState {
  /** Null until it is there. */
  readonly samples: StoredLapSamples | null;
  readonly problem: string | null;
  /** Whether it can help to try again. */
  readonly failed: boolean;
  /** Asks again, if it failed. */
  readonly retry: () => void;
}

type Answer = Omit<LapSamplesState, 'retry'>;

const LOADING: Answer = { samples: null, problem: null, failed: false };

/** Laps to keep, so that going back and forth between a few does not load them again. */
const KEPT = 8;

/** One lap as it was recorded. Keep `channels` the same between renders. */
export function useLapSamples(
  /** Null while its session is not known. */
  recordingId: string | null,
  lap: number | undefined,
  channels: readonly string[],
): LapSamplesState {
  const wanted =
    recordingId === null || lap === undefined || channels.length === 0
      ? null
      : `${recordingId} ${lap} ${channels.join()}`;
  const [answers, setAnswers] = useState<ReadonlyMap<string, Answer>>(new Map());
  const answer = wanted === null ? undefined : answers.get(wanted);
  const missing = answer === undefined ? wanted : null;

  useEffect(() => {
    if (missing === null) {
      return;
    }

    const controller = new AbortController();
    const settle = (state: Answer) => {
      if (!controller.signal.aborted) {
        setAnswers((kept) => new Map([...kept, [missing, state] as const].slice(-KEPT)));
      }
    };
    fetchLapsTelemetry(recordingId!, [lap!], channels, controller.signal).then(
      ({ laps }) =>
        settle(
          laps[0] === undefined
            ? { ...LOADING, problem: 'The read service did not answer with this lap.' }
            : { ...LOADING, samples: laps[0] },
        ),
      (cause: unknown) =>
        settle(
          cause instanceof ReadApiError && cause.status < 500 && cause.status !== 429
            ? { ...LOADING, problem: cause.message }
            : { ...LOADING, problem: `Lap ${lap} could not be loaded.`, failed: true },
        ),
    );

    return () => controller.abort();
  }, [missing, recordingId, lap, channels]);

  return {
    ...(answer ?? LOADING),
    retry: () => {
      if (answer?.failed === true) {
        setAnswers((kept) => new Map([...kept].filter(([key]) => key !== wanted)));
      }
    },
  };
}
