import { useEffect, useState } from 'react';
import { fetchSession, ReadApiError } from '../history/client';
import type { StoredRecording } from '../history/contracts';

const ASK_EVERY_MS = 3000;

/** So many times it is only a matter of waiting. After that something is wrong. */
const PATIENCE = 7;

/** A collector that could not reach the server for a while still sends everything afterwards. */
const LATER_MS = 15_000;
const MOST_TIMES = 50;

/** One recording that gives no answer must not keep the others waiting. */
const NO_ANSWER_MS = 5000;

/** What became of a live session in the store. */
export type StoredCopy =
  | {
      readonly is: 'stored';
      /** Of the driver that was asked for, or else of somebody who was with them. It finds the session. */
      readonly recordingId: string;
      readonly entryNumber: number;
    }
  | { readonly is: 'storing' | 'missing' | 'unreachable' };

/** What is known so far. A recording that was found once is not forgotten when asking again fails. */
interface Known {
  readonly question: string;
  readonly recordings: ReadonlyMap<string, StoredRecording>;
  readonly copy: StoredCopy | null;
}

/** The driver's newest recording, or else anybody's. */
function best(recordings: ReadonlyMap<string, StoredRecording>, driverKey: string | null) {
  const inOrder = [...recordings.values()].sort(
    (a, b) => Date.parse(a.startedAtUtc) - Date.parse(b.startedAtUtc),
  );
  const own = inOrder.findLast(({ simDriverId }) => simDriverId === driverKey);
  return { recording: own ?? inOrder[0], isOwn: own !== undefined };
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
  const [known, setKnown] = useState<Known | null>(null);

  useEffect(() => {
    if (wanted === '') {
      return;
    }

    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    const isComplete = (recording: StoredRecording | undefined) =>
      recording !== undefined && (!closed || recording.endedAtUtc !== undefined);

    const ask = async (ids: readonly string[], times: number) => {
      const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(NO_ANSWER_MS)]);
      const answers = await Promise.allSettled(ids.map((id) => fetchSession(id, signal)));
      if (controller.signal.aborted) {
        return;
      }

      const found = new Map<string, StoredRecording>();
      const open: string[] = [];
      let failed = false;
      answers.forEach((answer, i) => {
        const id = ids[i]!;
        if (answer.status === 'fulfilled') {
          answer.value.recordings.forEach((recording) =>
            found.set(recording.recordingId, recording),
          );
        } else {
          failed ||= !(answer.reason instanceof ReadApiError && answer.reason.isNotFound);
        }
        if (!isComplete(found.get(id))) {
          open.push(id);
        }
      });
      const patient = times < PATIENCE;

      setKnown((last) => {
        const before = last?.question === question ? last : null;
        const recordings = new Map([...(before?.recordings ?? []), ...found]);
        const { recording, isOwn } = best(recordings, driverKey);
        let copy: StoredCopy | null;
        if (recording === undefined) {
          copy = patient ? null : { is: failed ? 'unreachable' : 'missing' };
        } else if (
          // What was found before the session closed still leads there.
          before?.copy?.is !== 'stored' &&
          patient &&
          // One that is not there yet can be the driver's.
          (isOwn ? !isComplete(recording) : open.length > 0)
        ) {
          copy = { is: 'storing' };
        } else {
          const { recordingId, entryNumber } = recording;
          copy = { is: 'stored', recordingId, entryNumber };
        }
        return { question, recordings, copy };
      });

      if (open.length > 0 && times < MOST_TIMES) {
        timer = setTimeout(() => void ask(open, times + 1), patient ? ASK_EVERY_MS : LATER_MS);
      }
    };

    void ask(wanted.split(','), 1);

    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  }, [wanted, driverKey, closed, question]);

  return wanted !== '' && known?.question === question ? known.copy : null;
}
