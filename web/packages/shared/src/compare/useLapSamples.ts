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

const LOADING: Omit<LapSamplesState, 'retry'> = { samples: null, problem: null, failed: false };

/** One lap as it was recorded. Keep `channels` the same between renders. */
export function useLapSamples(
  /** Null while its session is not known. */
  recordingId: string | null,
  lap: number | undefined,
  channels: readonly string[],
): LapSamplesState {
  const [attempt, setAttempt] = useState(0);
  const wanted =
    recordingId === null || lap === undefined || channels.length === 0
      ? null
      : `${recordingId} ${lap} ${attempt} ${channels.join()}`;
  const [answer, setAnswer] = useState({ wanted: '', state: LOADING });

  useEffect(() => {
    if (wanted === null) {
      return;
    }

    const controller = new AbortController();
    const settle = (state: typeof LOADING) => {
      if (!controller.signal.aborted) {
        setAnswer({ wanted, state });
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
  }, [wanted, recordingId, lap, channels]);

  const state = answer.wanted === wanted ? answer.state : LOADING;

  return {
    ...state,
    retry: () => {
      if (state.failed) {
        setAttempt(attempt + 1);
      }
    },
  };
}
