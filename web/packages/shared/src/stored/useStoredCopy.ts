import { useEffect, useState } from 'react';
import { fetchSession, ReadApiError } from '../history/client';
import type { StoredSession } from '../history/contracts';

const ASK_EVERY_MS = 3000;

/** So many times it is only a matter of waiting. After that something is wrong. */
const PATIENCE = 7;

/** A collector that could not reach the server for a while still sends everything afterwards. */
const LATER_MS = 15_000;
const MOST_TIMES = 50;

/** What became of a live session in the store. */
export type StoredCopy =
  | {
      readonly is: 'stored';
      readonly sessionId: string;
      /** The car of the driver that was asked for, or else of one who recorded it. */
      readonly entryNumber: number;
    }
  | { readonly is: 'storing' | 'missing' | 'unreachable' };

/** The stored session of one of these recordings, with this driver in it if there is one. */
async function find(
  ids: readonly string[],
  driverKey: string | null,
  signal: AbortSignal,
): Promise<StoredSession | null> {
  let first: StoredSession | null = null;
  let problem: Error | null = null;
  for (const id of ids) {
    try {
      const session = await fetchSession(id, signal);
      if (session.recordings.some(({ simDriverId }) => simDriverId === driverKey)) {
        return session;
      }
      first ??= session;
    } catch (error) {
      if (!(error instanceof ReadApiError && error.isNotFound)) {
        problem = error as Error;
      }
    }
  }

  if (first === null && problem !== null) {
    throw problem;
  }
  return first;
}

/**
 * Looks for the stored session of a live one, by the recordings that the hub knew of. Null as long as there is
 * nothing to look for, and before the first answer.
 *
 * The end of a recording is the last thing that a collector sends, so nothing is missing once it is there. While
 * the session is still open there is no such end, and what is stored by then is shown.
 */
export function useStoredCopy(
  recordingIds: readonly string[],
  driverKey: string | null,
  closed: boolean,
): StoredCopy | null {
  const [copy, setCopy] = useState<StoredCopy | null>(null);
  const wanted = recordingIds.join();

  useEffect(() => {
    if (wanted === '') {
      return;
    }

    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    const ask = async (times: number) => {
      const patient = times < PATIENCE;
      let answer: StoredCopy | null;
      try {
        const session = await find(wanted.split(','), driverKey, controller.signal);
        const recording =
          session?.recordings.findLast(({ simDriverId }) => simDriverId === driverKey) ??
          session?.recordings[0];
        if (session === null || recording === undefined) {
          answer = patient ? null : { is: 'missing' };
        } else if (closed && recording.endedAtUtc === undefined && patient) {
          answer = { is: 'storing' };
        } else {
          const { entryNumber } = recording;
          answer = { is: 'stored', sessionId: session.sessionId, entryNumber };
        }
      } catch {
        answer = patient ? null : { is: 'unreachable' };
      }

      if (controller.signal.aborted) {
        return;
      }
      // What was found before still leads there.
      setCopy((last) => (last?.is === 'stored' && answer?.is !== 'stored' ? last : answer));
      if (answer?.is !== 'stored' && times < MOST_TIMES) {
        timer = setTimeout(() => void ask(times + 1), patient ? ASK_EVERY_MS : LATER_MS);
      }
    };

    void ask(1);

    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  }, [wanted, driverKey, closed]);

  return wanted === '' ? null : copy;
}
