import { useEffect, useState } from 'react';
import { fetchLapsTelemetry, ReadApiError } from '../history/client';
import type { StoredLapSamples } from '../history/contracts';

/** Laps of one driver. */
export interface WantedLaps {
  readonly from: readonly { readonly recordingId: string; readonly laps: readonly number[] }[];
  /** One part in so many of the samples, equally often on every lap. Null is all of them. */
  readonly every: number | null;
}

export const oneLap = (recordingId: string, lap: number): WantedLaps => ({
  from: [{ recordingId, laps: [lap] }],
  every: null,
});

export interface LapSamplesState {
  /** One for each lap. Null until they are there. */
  readonly samples: readonly StoredLapSamples[] | null;
  readonly problem: string | null;
  /** Whether it can help to try again. */
  readonly failed: boolean;
  /** Asks again, if it failed. */
  readonly retry: () => void;
}

type Answer = Omit<LapSamplesState, 'retry'>;

const LOADING: Answer = { samples: null, problem: null, failed: false };

/** Answers to keep, so that going back and forth between a few does not load them again. */
const KEPT = 8;
/** So many samples of older answers at most. Many laps at once take a lot of memory. */
const KEPT_SAMPLES = 60_000;

const sizeOf = ({ samples }: Answer) =>
  (samples ?? []).reduce((all, { sampleCount }) => all + sampleCount, 0);

/** The newest of them. The last two are always kept, because they are on screen. */
function withoutOldest(answers: readonly (readonly [string, Answer])[]): Map<string, Answer> {
  let size = 0;
  const kept = answers
    .toReversed()
    .slice(0, KEPT)
    .filter(([, answer], i) => {
      size += sizeOf(answer);
      return i < 2 || size <= KEPT_SAMPLES;
    });

  return new Map(kept.toReversed());
}

const nameOf = ({ from }: WantedLaps): string => {
  const laps = from.flatMap((part) => part.laps);
  return laps.length === 1 ? `Lap ${laps[0]}` : 'The laps';
};

interface Request extends WantedLaps {
  readonly channels: readonly string[];
}

/** A collector can be set to read the game four times as often as usual. */
const RETRIES = 2;

async function load(
  request: Request,
  signal: AbortSignal,
  retries = RETRIES,
): Promise<readonly StoredLapSamples[]> {
  const { from, every, channels } = request;
  try {
    const answers = await Promise.all(
      from.map(({ recordingId, laps }) =>
        fetchLapsTelemetry(recordingId, laps, channels, signal, undefined, every ?? undefined),
      ),
    );

    return answers.flatMap(({ laps }) => laps);
  } catch (cause) {
    // There are more samples than was expected of so many laps.
    if (every !== null && retries > 0 && cause instanceof ReadApiError && cause.status === 400) {
      return load({ ...request, every: every * 2 }, signal, retries - 1);
    }

    throw cause;
  }
}

/** Laps as they were recorded. */
export function useLapSamples(
  /** Null while it is not known. */
  laps: WantedLaps | null,
  channels: readonly string[],
): LapSamplesState {
  // As text, so that the same laps in another object are not another request.
  const wanted =
    laps === null || laps.from.length === 0 || channels.length === 0
      ? null
      : JSON.stringify({ ...laps, channels } satisfies Request);
  const [answers, setAnswers] = useState<ReadonlyMap<string, Answer>>(new Map());
  const answer = wanted === null ? undefined : answers.get(wanted);
  const missing = answer === undefined ? wanted : null;

  useEffect(() => {
    if (missing === null) {
      return;
    }

    const request = JSON.parse(missing) as Request;
    const controller = new AbortController();
    const settle = (state: Partial<Answer>) => {
      if (!controller.signal.aborted) {
        setAnswers((kept) => withoutOldest([...kept, [missing, { ...LOADING, ...state }]]));
      }
    };
    load(request, controller.signal).then(
      (samples) =>
        settle(
          samples.length === 0
            ? { problem: 'The read service did not answer with this lap.' }
            : { samples },
        ),
      (cause: unknown) =>
        settle(
          cause instanceof ReadApiError && cause.status < 500 && cause.status !== 429
            ? { problem: cause.message }
            : { problem: `${nameOf(request)} could not be loaded.`, failed: true },
        ),
    );

    return () => controller.abort();
  }, [missing]);

  return {
    ...(answer ?? LOADING),
    retry: () => {
      if (answer?.failed === true) {
        setAnswers((kept) => new Map([...kept].filter(([key]) => key !== wanted)));
      }
    },
  };
}
