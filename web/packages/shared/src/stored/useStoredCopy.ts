import { useEffect, useState } from 'react';
import { fetchSession, ReadApiError } from '../history/client';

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
      /** Of the driver that was asked for, or else of somebody who was with them. It finds the session. */
      readonly recordingId: string;
      readonly entryNumber: number;
    }
  | { readonly is: 'storing' | 'missing' | 'unreachable' };

/** The driver's newest recording, or else anybody's, and what stood in the way of finding a better one. */
async function look(ids: readonly string[], driverKey: string | null, signal: AbortSignal) {
  const answers = await Promise.allSettled(ids.map((id) => fetchSession(id, signal)));
  const recordings = answers
    .flatMap((answer) => (answer.status === 'fulfilled' ? answer.value.recordings : []))
    .toSorted((a, b) => Date.parse(a.startedAtUtc) - Date.parse(b.startedAtUtc));
  const own = recordings.findLast(({ simDriverId }) => simDriverId === driverKey);
  const problems = answers.flatMap((answer): unknown[] =>
    answer.status === 'rejected' ? [answer.reason] : [],
  );

  return {
    recording: own ?? recordings[0],
    /** One that is not there may still come, and may be the driver's. */
    unsure: own === undefined && problems.length > 0,
    failed: problems.some((error) => !(error instanceof ReadApiError && error.isNotFound)),
  };
}

/**
 * Looks for the stored session of a live one, by the recordings that the hub knew of. Null as long as there is
 * nothing to look for, and before the first answer.
 *
 * The end of a recording is the last thing that its collector sends, so it is waited for, but not for ever. While
 * the session is still open there is no such end, and what is stored by then is shown.
 */
export function useStoredCopy(
  recordingIds: readonly string[],
  driverKey: string | null,
  closed: boolean,
): StoredCopy | null {
  const wanted = recordingIds.join();
  const question = `${wanted} ${driverKey}`;
  const [answered, setAnswered] = useState<{ question: string; copy: StoredCopy } | null>(null);

  useEffect(() => {
    if (wanted === '') {
      return;
    }

    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    const ask = async (times: number) => {
      const found = await look(wanted.split(','), driverKey, controller.signal);
      if (controller.signal.aborted) {
        return;
      }

      const { recording, unsure, failed } = found;
      const patient = times < PATIENCE;
      let copy: StoredCopy | null;
      if (recording === undefined) {
        copy = patient ? null : { is: failed ? 'unreachable' : 'missing' };
      } else if (patient && (unsure || (closed && recording.endedAtUtc === undefined))) {
        copy = { is: 'storing' };
      } else {
        const { recordingId, entryNumber } = recording;
        copy = { is: 'stored', recordingId, entryNumber };
      }

      if (copy !== null) {
        // What was found before the session closed still leads there.
        setAnswered((last) =>
          last?.question === question && last.copy.is === 'stored' && copy.is !== 'stored'
            ? last
            : { question, copy },
        );
      }
      if ((copy?.is !== 'stored' || unsure) && times < MOST_TIMES) {
        timer = setTimeout(() => void ask(times + 1), patient ? ASK_EVERY_MS : LATER_MS);
      }
    };

    void ask(1);

    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  }, [wanted, driverKey, closed, question]);

  return wanted !== '' && answered?.question === question ? answered.copy : null;
}
